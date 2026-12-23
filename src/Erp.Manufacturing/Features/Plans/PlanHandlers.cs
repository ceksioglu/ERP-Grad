using System.Globalization;
using Erp.Manufacturing.Data;
using Erp.Manufacturing.Errors;
using Erp.Manufacturing.Features.Engineering;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Sales;
using Erp.Shared.Errors;
using Erp.Shared.Rules;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Manufacturing.Features.Plans;

/// <summary>Statuses of production plans.</summary>
internal static class PlanStatus
{
    public const string Draft = "DRAFT";
    public const string Approved = "APPROVED";
    public const string Closed = "CLOSED";

    /// <summary>The status in the caller's language.</summary>
    public static string Label(string status) => Erp.Shared.Resources.Labels.Get("plan_status", status);
}

internal static class PlanRows
{
    /// <summary>Loads a plan for changing and locks it until the command ends. 404 plan_not_found.</summary>
    public static async Task<ProductionPlan> LockPlanAsync(this ManufacturingDbContext db, int planId, CancellationToken cancellationToken) =>
        (await db.ProductionPlans
            .FromSql($"SELECT * FROM planning.production_plan WHERE production_plan_id = {planId} FOR NO KEY UPDATE")
            .ToListAsync(cancellationToken)).SingleOrDefault()
        ?? throw new ErpException(ManufacturingErrors.PlanNotFound, planId);

    /// <summary>The same, for a draft: only drafts change. 409 plan_not_draft.</summary>
    public static async Task<ProductionPlan> LockDraftPlanAsync(this ManufacturingDbContext db, int planId, CancellationToken cancellationToken)
    {
        var plan = await db.LockPlanAsync(planId, cancellationToken);
        return plan.Status == PlanStatus.Draft ? plan : throw new ErpException(ManufacturingErrors.PlanNotDraft, plan.PlanNo);
    }
}

/// <summary>
/// Draft production plans and their lines (MFG-5 to MFG-8). Only drafts change. A line for a customer order counts
/// toward the order line's planned quantity as soon as it's added, through Sales' <see cref="ISalesPlanning"/>; changing
/// or removing it, or deleting the draft, gives it back.
/// </summary>
internal sealed class PlanHandlers(ManufacturingDbContext db, PlanQueries queries, ICurrentUser user, IPostingRules rules, ISalesPlanning sales) :
    ICommandHandler<CreatePlan, PlanDetails>,
    ICommandHandler<UpdatePlan, PlanDetails>,
    ICommandHandler<DeletePlan, Done>,
    ICommandHandler<AddPlanLine, PlanDetails>,
    ICommandHandler<ChangePlanLine, PlanDetails>,
    ICommandHandler<RemovePlanLine, PlanDetails>
{
    public async Task<PlanDetails> HandleAsync(CreatePlan command, CancellationToken cancellationToken)
    {
        var (start, end) = Period(command.Plan);
        var plan = new ProductionPlan
        {
            PlanNo = await NextPlanNoAsync(start.Year, cancellationToken),
            PlanName = command.Plan.PlanName!.Trim(),
            PeriodStart = start,
            PeriodEnd = end,
            Status = PlanStatus.Draft,
            CreatedBy = user.EmployeeId,
        };
        db.ProductionPlans.Add(plan);
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(plan.ProductionPlanId, cancellationToken);
    }

    public async Task<PlanDetails> HandleAsync(UpdatePlan command, CancellationToken cancellationToken)
    {
        var plan = await LockDraftAsync(command.PlanId, cancellationToken);
        var (start, end) = Period(command.Plan);
        // MFG-5: the period can't shrink below its lines. The plan is locked, so no line can change meanwhile.
        if (await db.ProductionPlanLines.AnyAsync(
                line => line.ProductionPlanId == plan.ProductionPlanId && (line.PlannedStartDate < start || line.PlannedFinishDate > end),
                cancellationToken))
        {
            throw new ErpException(ManufacturingErrors.PlanLineOutsidePeriod, Day(start), Day(end));
        }
        plan.PlanName = command.Plan.PlanName!.Trim();
        plan.PeriodStart = start;
        plan.PeriodEnd = end;
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(plan.ProductionPlanId, cancellationToken);
    }

    public async Task<Done> HandleAsync(DeletePlan command, CancellationToken cancellationToken)
    {
        var plan = await LockDraftAsync(command.PlanId, cancellationToken);
        var forOrders = await db.ProductionPlanLines
            .Where(line => line.ProductionPlanId == plan.ProductionPlanId && line.SalesOrderLineId != null)
            .OrderBy(line => line.SalesOrderLineId)
            .Select(line => new { Sale = line.SalesOrderLineId!.Value, line.PlannedQuantity })
            .ToListAsync(cancellationToken);
        foreach (var line in forOrders)
        {
            await sales.AddPlannedQuantityAsync(line.Sale, -line.PlannedQuantity, cancellationToken); // MFG-8: give it back
        }
        db.ProductionPlans.Remove(plan); // the database deletes its lines with it
        await db.SaveChangesAsync(cancellationToken);
        return Done.Value;
    }

    public async Task<PlanDetails> HandleAsync(AddPlanLine command, CancellationToken cancellationToken)
    {
        var plan = await LockDraftAsync(command.PlanId, cancellationToken);
        await CheckLineAsync(plan, command.Line, cancellationToken);
        var lastLine = await db.ProductionPlanLines.Where(line => line.ProductionPlanId == plan.ProductionPlanId)
            .MaxAsync(line => (int?)line.LineNo, cancellationToken) ?? 0;
        var line = new ProductionPlanLine { ProductionPlanId = plan.ProductionPlanId, LineNo = lastLine + 1 };
        Apply(command.Line, line);
        db.ProductionPlanLines.Add(line);
        await db.SaveChangesAsync(cancellationToken);
        await AdjustOrdersAsync(null, 0, line.SalesOrderLineId, line.PlannedQuantity, cancellationToken); // MFG-8
        return await queries.GetAsync(plan.ProductionPlanId, cancellationToken);
    }

    public async Task<PlanDetails> HandleAsync(ChangePlanLine command, CancellationToken cancellationToken)
    {
        var plan = await LockDraftAsync(command.PlanId, cancellationToken);
        var line = await LineAsync(plan.ProductionPlanId, command.PlanLineId, cancellationToken);
        await CheckLineAsync(plan, command.Line, cancellationToken);
        var (before, quantityBefore) = (line.SalesOrderLineId, line.PlannedQuantity);
        Apply(command.Line, line);
        await db.SaveChangesAsync(cancellationToken);
        await AdjustOrdersAsync(before, quantityBefore, line.SalesOrderLineId, line.PlannedQuantity, cancellationToken); // MFG-8
        return await queries.GetAsync(plan.ProductionPlanId, cancellationToken);
    }

    public async Task<PlanDetails> HandleAsync(RemovePlanLine command, CancellationToken cancellationToken)
    {
        var plan = await LockDraftAsync(command.PlanId, cancellationToken);
        var line = await LineAsync(plan.ProductionPlanId, command.PlanLineId, cancellationToken);
        db.ProductionPlanLines.Remove(line);
        await db.SaveChangesAsync(cancellationToken);
        await AdjustOrdersAsync(line.SalesOrderLineId, line.PlannedQuantity, null, 0, cancellationToken); // MFG-8: give it back
        return await queries.GetAsync(plan.ProductionPlanId, cancellationToken);
    }

    /// <summary>The checks every new or changed line passes: MFG-5, MFG-1, CORE-6, and for a customer order MFG-6 and MFG-7.</summary>
    private async Task CheckLineAsync(ProductionPlan plan, PlanLineRequest request, CancellationToken cancellationToken)
    {
        var (start, finish) = (request.PlannedStartDate!.Value, request.PlannedFinishDate!.Value);
        if (finish < start)
        {
            throw new ErpException(ManufacturingErrors.InvalidPlanLineDates);
        }
        if (start < plan.PeriodStart || finish > plan.PeriodEnd)
        {
            throw new ErpException(ManufacturingErrors.PlanLineOutsidePeriod, Day(plan.PeriodStart), Day(plan.PeriodEnd)); // MFG-5
        }
        var item = await db.ManufacturableItemAsync(request.ItemId!.Value, cancellationToken); // MFG-1
        await rules.EnsureWholeQuantitiesAsync([new ItemQuantity(item.ItemId, request.PlannedQuantity)], cancellationToken); // CORE-6
        if (request.SalesOrderLineId is not { } saleId)
        {
            return;
        }

        // The order stays locked FOR SHARE until the command ends, so it can't be cancelled or redated, and nothing ships, meanwhile.
        var order = (await db.SalesOrders
                .FromSql($"SELECT o.* FROM sales.sales_order o JOIN sales.sales_order_line l ON l.order_id = o.order_id WHERE l.order_line_id = {saleId} FOR SHARE OF o")
                .AsNoTracking()
                .ToListAsync(cancellationToken)).SingleOrDefault()
            ?? throw new ErpException(ManufacturingErrors.UnknownSalesOrderLine, saleId);
        var orderedItem = await db.SalesOrderLines.Where(sale => sale.OrderLineId == saleId).Select(sale => sale.ItemId).SingleAsync(cancellationToken);
        if (orderedItem != item.ItemId)
        {
            throw new ErpException(ManufacturingErrors.PlanLineItemMismatch); // MFG-6
        }
        if (order.Status != "CONFIRMED")
        {
            throw new ErpException(ManufacturingErrors.SalesOrderNotConfirmed, order.OrderNo); // MFG-7
        }
        if (order.OrderedOn > start)
        {
            throw new ErpException(ManufacturingErrors.PlanLineBeforeOrder, order.OrderNo, Day(order.OrderedOn)); // MFG-7
        }
    }

    /// <summary>
    /// MFG-8: moves planned quantity between customer order lines when a plan line's order or quantity changes. Sales
    /// changes the running total in SQL and refuses (409) going above the ordered quantity; then nothing here is saved.
    /// Planning more for an order also stops at what's left to ship. Planning less is always allowed.
    /// </summary>
    private async Task AdjustOrdersAsync(int? before, decimal quantityBefore, int? after, decimal quantityAfter, CancellationToken cancellationToken)
    {
        if (before == after)
        {
            if (after is { } sale && quantityAfter != quantityBefore)
            {
                await sales.AddPlannedQuantityAsync(sale, quantityAfter - quantityBefore, cancellationToken);
                if (quantityAfter > quantityBefore)
                {
                    await db.EnsureLeftToShipAsync([sale], cancellationToken);
                }
            }
            return;
        }
        if (before is { } previous)
        {
            await sales.AddPlannedQuantityAsync(previous, -quantityBefore, cancellationToken);
        }
        if (after is { } next)
        {
            await sales.AddPlannedQuantityAsync(next, quantityAfter, cancellationToken);
            await db.EnsureLeftToShipAsync([next], cancellationToken);
        }
    }

    private static void Apply(PlanLineRequest request, ProductionPlanLine line)
    {
        line.ItemId = request.ItemId!.Value;
        line.SalesOrderLineId = request.SalesOrderLineId;
        line.PlannedQuantity = request.PlannedQuantity;
        line.PlannedStartDate = request.PlannedStartDate!.Value;
        line.PlannedFinishDate = request.PlannedFinishDate!.Value;
    }

    private static (DateOnly Start, DateOnly End) Period(PlanRequest request)
    {
        var (start, end) = (request.PeriodStart!.Value, request.PeriodEnd!.Value);
        EarliestDay.EnsureNotBefore(start); // the lines are inside the period (MFG-5), so this covers them too
        return end < start ? throw new ErpException(ManufacturingErrors.InvalidPlanPeriod) : (start, end);
    }

    private Task<ProductionPlan> LockDraftAsync(int planId, CancellationToken cancellationToken) => db.LockDraftPlanAsync(planId, cancellationToken);

    private async Task<ProductionPlanLine> LineAsync(int planId, int lineId, CancellationToken cancellationToken) =>
        await db.ProductionPlanLines.SingleOrDefaultAsync(line => line.ProductionPlanLineId == lineId && line.ProductionPlanId == planId, cancellationToken)
        ?? throw new ErpException(ManufacturingErrors.PlanLineNotFound, planId, lineId);

    /// <summary>
    /// The next plan number of the year: PP-2026-0001, PP-2026-0002, … Numbers in another form, such as the sample
    /// plan's PP-2026-11, don't count. Plans being created take turns, so two never get the same number.
    /// </summary>
    private async Task<string> NextPlanNoAsync(int year, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext('planning.plan numbers'))", cancellationToken);
        var prefix = $"PP-{year:D4}-";
        var used = await db.ProductionPlans.Where(plan => plan.PlanNo.StartsWith(prefix)).Select(plan => plan.PlanNo).ToListAsync(cancellationToken);
        var last = used
            .Where(no => no.Length == prefix.Length + 4 && no[prefix.Length..].All(char.IsAsciiDigit))
            .Select(no => int.Parse(no[prefix.Length..], CultureInfo.InvariantCulture))
            .DefaultIfEmpty(0)
            .Max();
        return $"{prefix}{last + 1:D4}";
    }

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
