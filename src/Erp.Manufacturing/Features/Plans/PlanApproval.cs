using Erp.Manufacturing.Data;
using Erp.Manufacturing.Errors;
using Erp.Manufacturing.Features.Engineering;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Purchasing;
using Erp.Shared.Contracts.Sales;
using Erp.Shared.Errors;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Manufacturing.Features.Plans;

/// <summary>A plan's material requirements: a preview while it's a draft, what approval saved once it's approved.</summary>
/// <param name="PlanId">The plan's id.</param>
/// <param name="PlanNo">Its number.</param>
/// <param name="Status">DRAFT, APPROVED or CLOSED.</param>
/// <param name="StatusLabel">The status, in the caller's language.</param>
/// <param name="IsPreview">True for a draft: what approving it now would do. Stock may change before it's approved.</param>
/// <param name="Components">Each component the plan needs, by date.</param>
/// <param name="LinesToAdd">For a draft, the lines approval would add for sub-assemblies it has to make. Empty once approved: they're plan lines then.</param>
public sealed record PlanRequirements(
    int PlanId, string PlanNo, string Status, string StatusLabel, bool IsPreview,
    IReadOnlyList<ComponentRequirement> Components, IReadOnlyList<SubAssemblyLine> LinesToAdd);

/// <summary>One component across the whole plan.</summary>
/// <param name="ItemId">The component.</param>
/// <param name="ItemCode">Its code.</param>
/// <param name="ItemName">Its name.</param>
/// <param name="UnitCode">The unit the quantities are in.</param>
/// <param name="UnitLabel">That unit, in the caller's language.</param>
/// <param name="GrossRequirement">How much the plan's lines need, scrap included.</param>
/// <param name="OnHand">Stock on hand across all locations: now for a draft, when it was approved otherwise.</param>
/// <param name="ClaimedByOtherPlans">
/// How much of that stock other approved plans and their unfinished production orders still need, at the same moment
/// (P-4). The plan nets its needs against on hand less this, never below nothing.
/// </param>
/// <param name="PlannedProduction">How much the plan makes of it, for stock, whether or not it's finished in time.</param>
/// <param name="ToBuy">What has to be bought, rounded up: what's missing on the day the most is. Approval asks Purchasing for it (MFG-23).</param>
/// <param name="NeededBy">When the first line that needs it starts.</param>
public sealed record ComponentRequirement(
    int ItemId, string ItemCode, string ItemName, string UnitCode, string UnitLabel,
    decimal GrossRequirement, decimal OnHand, decimal ClaimedByOtherPlans, decimal PlannedProduction, decimal ToBuy, DateOnly NeededBy);

/// <summary>A line approval adds, to make a sub-assembly the plan is short of.</summary>
/// <param name="ItemId">The sub-assembly.</param>
/// <param name="ItemCode">Its code.</param>
/// <param name="ItemName">Its name.</param>
/// <param name="PlannedQuantity">How much to make.</param>
/// <param name="PlannedStartDate">When it starts: its lead time before it finishes.</param>
/// <param name="PlannedFinishDate">The day before the plan is first short of it.</param>
public sealed record SubAssemblyLine(int ItemId, string ItemCode, string ItemName, decimal PlannedQuantity, DateOnly PlannedStartDate, DateOnly PlannedFinishDate);

/// <summary>
/// Approves a draft: adds lines for the sub-assemblies it has to make, saves its requirements and stock snapshot, and
/// asks Purchasing for what it has to buy (MFG-23).
/// </summary>
public sealed record ApprovePlan(int PlanId) : ICommand<PlanDetails>;

/// <summary>
/// Closes an approved plan once none of its production orders is unfinished. What it didn't make goes back to the
/// customer order lines it planned for (MFG-8), and its orders take no more receipts.
/// </summary>
public sealed record ClosePlan(int PlanId) : ICommand<PlanDetails>;

internal sealed class PlanApprovalHandlers(
    ManufacturingDbContext db, PlanQueries queries, ICurrentUser user, IRequisitionService requisitions, ISalesPlanning sales) :
    ICommandHandler<ApprovePlan, PlanDetails>,
    ICommandHandler<ClosePlan, PlanDetails>
{
    public async Task<PlanDetails> HandleAsync(ApprovePlan command, CancellationToken cancellationToken)
    {
        var plan = await db.LockDraftPlanAsync(command.PlanId, cancellationToken); // its lines can't change meanwhile
        await CheckLeftToShipAsync(plan.ProductionPlanId, cancellationToken); // MFG-8: goods may have shipped since the lines were added
        // Approvals take turns, so each one sees what the one before it claimed of the stock (P-4).
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext('planning.plan approval'))", cancellationToken);
        // The approved BOMs and routings the explosion reads stay as they are until this commits: ending, retiring or
        // replacing one waits for it.
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM engineering.bom WHERE status = 'APPROVED' ORDER BY bom_id FOR SHARE", cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM engineering.routing WHERE status = 'APPROVED' ORDER BY routing_id FOR SHARE", cancellationToken);
        var lines = await db.ProductionPlanLines.Where(line => line.ProductionPlanId == plan.ProductionPlanId).ToListAsync(cancellationToken);
        foreach (var itemId in lines.Select(line => line.ItemId).Distinct().Order())
        {
            await db.ManufacturableItemAsync(itemId, cancellationToken); // MFG-1, with the item locked FOR SHARE
        }

        var explosion = await new PlanExplosion(db).RunAsync(plan, lines, cancellationToken, lockItems: true); // and the items it decides on
        db.ProductionPlanLines.AddRange(explosion.NewLines);
        db.MaterialRequirements.AddRange(explosion.Requirements.Select(requirement => new MaterialRequirement
        {
            ProductionPlanLine = requirement.Line,
            ComponentItemId = requirement.ComponentItemId,
            GrossRequirement = requirement.Gross,
            NeededByDate = requirement.NeededBy,
        }));
        db.PlanStockSnapshots.AddRange(explosion.Components.Select(component => new PlanStockSnapshot
        {
            ProductionPlanId = plan.ProductionPlanId,
            ItemId = component.Item.ItemId,
            OnHandQuantity = component.OnHand,
            ClaimedQuantity = component.Claimed,
        }));
        plan.Status = PlanStatus.Approved;
        plan.ApprovedBy = user.EmployeeId;
        await db.SaveChangesAsync(cancellationToken);

        // MFG-23: one requisition for everything the plan has to buy, needed when the plan is first short of any of it.
        var toBuy = explosion.Components.Where(component => component.ToBuy > 0).ToList();
        if (toBuy.Count > 0)
        {
            await requisitions.CreateForShortagesAsync(
                plan.ProductionPlanId,
                [.. toBuy.Select(component => new ShortageLine(component.Item.ItemId, component.ToBuy))],
                toBuy.Min(component => component.ShortFrom!.Value),
                cancellationToken);
        }
        return await queries.GetAsync(plan.ProductionPlanId, cancellationToken);
    }

    private async Task CheckLeftToShipAsync(int planId, CancellationToken cancellationToken)
    {
        // Shipping waits for the same lock, so what's shipped can't change until this commits.
        await db.Database.ExecuteSqlAsync(
            $"""
            SELECT 1 FROM sales.sales_order
            WHERE order_id IN (SELECT sale.order_id FROM sales.sales_order_line sale
                               JOIN planning.production_plan_line line ON line.sales_order_line_id = sale.order_line_id
                               WHERE line.production_plan_id = {planId})
            ORDER BY order_id FOR SHARE
            """, cancellationToken);
        var sales = await db.ProductionPlanLines
            .Where(line => line.ProductionPlanId == planId && line.SalesOrderLineId != null)
            .Select(line => line.SalesOrderLineId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);
        await db.EnsureLeftToShipAsync(sales, cancellationToken);
    }

    public async Task<PlanDetails> HandleAsync(ClosePlan command, CancellationToken cancellationToken)
    {
        var plan = await db.LockPlanAsync(command.PlanId, cancellationToken);
        if (plan.Status != PlanStatus.Approved)
        {
            throw new ErpException(ManufacturingErrors.PlanNotApproved, plan.PlanNo);
        }
        var open = await db.ProductionOrders
            .Where(order => order.ProductionPlanLine.ProductionPlanId == plan.ProductionPlanId && ProductionOrderStatus.Unfinished.Contains(order.Status))
            .OrderBy(order => order.OrderNo)
            .Select(order => order.OrderNo)
            .FirstOrDefaultAsync(cancellationToken);
        if (open is not null)
        {
            throw new ErpException(ManufacturingErrors.PlanHasOpenOrders, plan.PlanNo, open);
        }

        // MFG-8: what the plan didn't make goes back to the customer order lines, so another plan can cover it. Every
        // order is finished, and receipts hold the plan FOR SHARE, so what the orders received is final: a cancelled
        // order received nothing, and one completed short gives back what it didn't make.
        var unmade = (await db.ProductionPlanLines.AsNoTracking()
                .Where(line => line.ProductionPlanId == plan.ProductionPlanId && line.SalesOrderLineId != null)
                .Select(line => new
                {
                    Sale = line.SalesOrderLineId!.Value,
                    Unmade = line.PlannedQuantity - line.ProductionOrders.Sum(order => order.ReceivedQuantity),
                })
                .ToListAsync(cancellationToken))
            .GroupBy(line => line.Sale, line => line.Unmade)
            .OrderBy(sale => sale.Key);
        foreach (var sale in unmade.Where(sale => sale.Sum() > 0))
        {
            await sales.AddPlannedQuantityAsync(sale.Key, -sale.Sum(), cancellationToken);
        }
        plan.Status = PlanStatus.Closed;
        await db.SaveChangesAsync(cancellationToken);
        await requisitions.WithdrawForPlanAsync(plan.ProductionPlanId, plan.PlanNo, cancellationToken); // MFG-23: it buys nothing more
        return await queries.GetAsync(plan.ProductionPlanId, cancellationToken);
    }
}
