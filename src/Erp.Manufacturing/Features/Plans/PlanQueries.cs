using Erp.Manufacturing.Data;
using Erp.Manufacturing.Errors;
using Erp.Manufacturing.Features.Engineering;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Erp.Shared.Resources;
using Microsoft.EntityFrameworkCore;

namespace Erp.Manufacturing.Features.Plans;

/// <summary>Reads production plans.</summary>
public sealed class PlanQueries(ManufacturingDbContext db)
{
    /// <summary>Plans, the latest period first, optionally in one status.</summary>
    public async Task<Paged<PlanSummary>> ListAsync(string? status, PageRequest paging, CancellationToken cancellationToken)
    {
        var page = await db.ProductionPlans.AsNoTracking()
            .Where(plan => status == null || plan.Status == status)
            .OrderByDescending(plan => plan.PeriodStart).ThenByDescending(plan => plan.ProductionPlanId)
            .Select(plan => new
            {
                plan.ProductionPlanId, plan.PlanNo, plan.PlanName, plan.PeriodStart, plan.PeriodEnd, plan.Status,
                LineCount = plan.ProductionPlanLines.Count,
            })
            .ToPageAsync(paging, cancellationToken);
        return new Paged<PlanSummary>(
            [.. page.Items.Select(plan => new PlanSummary(
                plan.ProductionPlanId, plan.PlanNo, plan.PlanName, plan.PeriodStart, plan.PeriodEnd, plan.Status, PlanStatus.Label(plan.Status), plan.LineCount))],
            page.Page, page.PageSize, page.Total);
    }

    /// <summary>
    /// Lines of confirmed customer orders with quantity left to plan, for active items the company makes: the ones a
    /// plan line can be added for. The oldest order first. <paramref name="search"/> matches part of the order number or
    /// of the item's code or name, ignoring case.
    /// </summary>
    public async Task<Paged<OrderLineToPlan>> OrderLinesToPlanAsync(string? search, int? itemId, PageRequest paging, CancellationToken cancellationToken)
    {
        var pattern = Search.Contains(search);
        var page = await db.SalesOrderLines.AsNoTracking()
            .Where(line => line.Order.Status == "CONFIRMED" && line.PlannedQuantity < line.Quantity
                           && line.Item.IsManufacturable && line.Item.IsActive
                           && (itemId == null || line.ItemId == itemId)
                           && (pattern == null
                               || EF.Functions.ILike(line.Order.OrderNo, pattern, Search.Escape)
                               || EF.Functions.ILike(line.Item.ItemCode, pattern, Search.Escape)
                               || EF.Functions.ILike(line.Item.ItemName, pattern, Search.Escape)))
            .OrderBy(line => line.Order.OrderedOn).ThenBy(line => line.Order.OrderNo).ThenBy(line => line.LineNo)
            .Select(line => new
            {
                line.OrderLineId, line.OrderId, line.Order.OrderNo, line.Order.OrderedOn, line.LineNo,
                line.ItemId, line.Item.ItemCode, line.Item.ItemName, line.Item.UnitCode, line.Quantity, line.PlannedQuantity,
            })
            .ToPageAsync(paging, cancellationToken);
        return new Paged<OrderLineToPlan>(
            [.. page.Items.Select(line => new OrderLineToPlan(
                line.OrderLineId, line.OrderId, line.OrderNo, line.OrderedOn, line.LineNo, line.ItemId, line.ItemCode, line.ItemName,
                line.UnitCode, Labels.Unit(line.UnitCode), line.Quantity, line.PlannedQuantity, line.Quantity - line.PlannedQuantity))],
            page.Page, page.PageSize, page.Total);
    }

    /// <summary>
    /// The plan's material requirements. For a draft, a preview of what approving it now would do, with the errors
    /// approval would give (409); otherwise what approval saved, with the stock it saw. 404 plan_not_found.
    /// </summary>
    public async Task<PlanRequirements> RequirementsAsync(int planId, CancellationToken cancellationToken)
    {
        var plan = await db.ProductionPlans.AsNoTracking().SingleOrDefaultAsync(plan => plan.ProductionPlanId == planId, cancellationToken)
            ?? throw new ErpException(ManufacturingErrors.PlanNotFound, planId);
        var lines = await db.ProductionPlanLines.AsNoTracking().Where(line => line.ProductionPlanId == planId).ToListAsync(cancellationToken);
        if (plan.Status == PlanStatus.Draft)
        {
            var explosion = await new PlanExplosion(db).RunAsync(plan, lines, cancellationToken); // reads only: nothing is saved
            var added = explosion.NewLines.Select(line => line.ItemId).ToList();
            var names = await db.Items.AsNoTracking().Where(item => added.Contains(item.ItemId))
                .ToDictionaryAsync(item => item.ItemId, cancellationToken);
            return Requirements(plan, true,
                explosion.Components.Select(need => Row(need.Item, need.Gross, need.OnHand, need.Claimed, need.PlannedProduction, need.ToBuy, need.NeededBy)),
                [.. explosion.NewLines.Select(line => new SubAssemblyLine(
                    line.ItemId, names[line.ItemId].ItemCode, names[line.ItemId].ItemName, line.PlannedQuantity, line.PlannedStartDate, line.PlannedFinishDate))]);
        }

        var needs = (await db.MaterialRequirements.AsNoTracking()
                .Where(requirement => requirement.ProductionPlanLine.ProductionPlanId == planId)
                .Select(requirement => new { requirement.ComponentItemId, requirement.GrossRequirement, requirement.NeededByDate })
                .ToListAsync(cancellationToken))
            .ToLookup(requirement => requirement.ComponentItemId, requirement => (Quantity: requirement.GrossRequirement, NeededBy: requirement.NeededByDate));
        var snapshot = await db.PlanStockSnapshots.AsNoTracking().Where(stock => stock.ProductionPlanId == planId)
            .ToDictionaryAsync(stock => stock.ItemId, stock => (OnHand: stock.OnHandQuantity, Claimed: stock.ClaimedQuantity), cancellationToken);
        var ids = needs.Select(need => need.Key).ToList();
        var items = await db.Items.AsNoTracking().Where(item => ids.Contains(item.ItemId)).ToDictionaryAsync(item => item.ItemId, cancellationToken);
        var fractions = await db.UnitOfMeasures.AsNoTracking().ToDictionaryAsync(unit => unit.UnitCode, unit => unit.AllowsFractions, cancellationToken);
        var forStock = lines.Where(line => line.SalesOrderLineId == null).ToLookup(line => line.ItemId);
        return Requirements(plan, false,
            needs.Select(need =>
            {
                var (item, stock) = (items[need.Key], snapshot.GetValueOrDefault(need.Key));
                var shortage = PlanExplosion.ShortageOf([.. need], PlanningStock.Free(stock.OnHand, stock.Claimed), forStock[need.Key]); // as approval worked it out
                return Row(
                    item, need.Sum(part => part.Quantity), stock.OnHand, stock.Claimed, forStock[need.Key].Sum(line => line.PlannedQuantity),
                    shortage is null ? 0 : Quantities.RoundUp(shortage.Quantity, item, fractions), need.Min(part => part.NeededBy));
            }),
            []);
    }

    private static PlanRequirements Requirements(ProductionPlan plan, bool preview, IEnumerable<ComponentRequirement> rows, IReadOnlyList<SubAssemblyLine> linesToAdd) =>
        new(plan.ProductionPlanId, plan.PlanNo, plan.Status, PlanStatus.Label(plan.Status), preview,
            [.. rows.OrderBy(row => row.NeededBy).ThenBy(row => row.ItemCode, StringComparer.Ordinal)], linesToAdd);

    private static ComponentRequirement Row(Item item, decimal gross, decimal onHand, decimal claimed, decimal planned, decimal toBuy, DateOnly neededBy) =>
        new(item.ItemId, item.ItemCode, item.ItemName, item.UnitCode, Labels.Unit(item.UnitCode), gross, onHand, claimed, planned, toBuy, neededBy);

    /// <summary>One plan with its lines, or 404 plan_not_found.</summary>
    public async Task<PlanDetails> GetAsync(int planId, CancellationToken cancellationToken)
    {
        var plan = await db.ProductionPlans.AsNoTracking()
            .Where(plan => plan.ProductionPlanId == planId)
            .Select(plan => new
            {
                plan.ProductionPlanId, plan.PlanNo, plan.PlanName, plan.PeriodStart, plan.PeriodEnd, plan.Status, plan.CreatedBy, plan.ApprovedBy,
                Lines = plan.ProductionPlanLines.OrderBy(line => line.LineNo).Select(line => new
                {
                    line.ProductionPlanLineId, line.LineNo, line.ItemId, line.Item.ItemCode, line.Item.ItemName, line.Item.UnitCode,
                    line.SalesOrderLineId, SalesOrderNo = line.SalesOrderLine == null ? null : line.SalesOrderLine.Order.OrderNo,
                    line.PlannedQuantity, line.AssignedQuantity, line.PlannedStartDate, line.PlannedFinishDate,
                }).ToList(),
            })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new ErpException(ManufacturingErrors.PlanNotFound, planId);
        return new PlanDetails(
            plan.ProductionPlanId, plan.PlanNo, plan.PlanName, plan.PeriodStart, plan.PeriodEnd, plan.Status, PlanStatus.Label(plan.Status),
            plan.CreatedBy, plan.ApprovedBy,
            [.. plan.Lines.Select(line => new PlanLineDetails(
                line.ProductionPlanLineId, line.LineNo, line.ItemId, line.ItemCode, line.ItemName, line.UnitCode, Labels.Unit(line.UnitCode),
                line.SalesOrderLineId, line.SalesOrderNo, line.PlannedQuantity, line.AssignedQuantity, line.PlannedStartDate, line.PlannedFinishDate))]);
    }
}
