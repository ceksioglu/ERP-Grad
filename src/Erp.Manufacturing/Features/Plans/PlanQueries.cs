using Erp.Manufacturing.Data;
using Erp.Manufacturing.Errors;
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
