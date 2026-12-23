using Erp.Manufacturing.Data;
using Erp.Manufacturing.Errors;
using Erp.Manufacturing.Features.Engineering;
using Erp.Shared.Contracts.Manufacturing;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Erp.Shared.Resources;
using Microsoft.EntityFrameworkCore;

namespace Erp.Manufacturing.Features.Orders;

/// <summary>Reads production orders.</summary>
public sealed class ProductionOrderQueries(ManufacturingDbContext db)
{
    /// <summary>Orders, the latest planned start first, optionally by status, plan, item or responsible employee.</summary>
    public async Task<Paged<ProductionOrderSummary>> ListAsync(
        string? status, int? planId, int? itemId, int? responsibleEmployeeId, PageRequest paging, CancellationToken cancellationToken)
    {
        var page = await db.ProductionOrders.AsNoTracking()
            .Where(order => status == null || order.Status == status)
            .Where(order => planId == null || order.ProductionPlanLine.ProductionPlanId == planId)
            .Where(order => itemId == null || order.ItemId == itemId)
            .Where(order => responsibleEmployeeId == null || order.ResponsibleEmployeeId == responsibleEmployeeId)
            .OrderByDescending(order => order.PlannedStartDate).ThenByDescending(order => order.ProductionOrderId)
            .Select(order => new
            {
                order.ProductionOrderId, order.OrderNo, order.ItemId, order.Item.ItemCode, order.Item.ItemName, order.PlannedQuantity, order.ReceivedQuantity,
                order.Status, order.PlannedStartDate, order.PlannedFinishDate, order.ResponsibleEmployeeId,
            })
            .ToPageAsync(paging, cancellationToken);
        return new Paged<ProductionOrderSummary>(
            [.. page.Items.Select(order => new ProductionOrderSummary(
                order.ProductionOrderId, order.OrderNo, order.ItemId, order.ItemCode, order.ItemName, order.PlannedQuantity, order.ReceivedQuantity,
                order.Status, OrderStatus.Label(order.Status), order.PlannedStartDate, order.PlannedFinishDate, order.ResponsibleEmployeeId))],
            page.Page, page.PageSize, page.Total);
    }

    /// <summary>One order with its components and operations, or 404 production_order_not_found.</summary>
    public async Task<ProductionOrderDetails> GetAsync(int orderId, CancellationToken cancellationToken)
    {
        var order = await db.ProductionOrders.AsNoTracking()
            .Where(order => order.ProductionOrderId == orderId)
            .Select(order => new
            {
                order.ProductionOrderId, order.OrderNo, order.ProductionPlanLine.ProductionPlanId, order.ProductionPlanLine.ProductionPlan.PlanNo,
                PlanStatus = order.ProductionPlanLine.ProductionPlan.Status,
                order.ProductionPlanLineId, order.ItemId, order.Item.ItemCode, order.Item.ItemName, order.Item.UnitCode,
                order.BomId, BomRevision = order.Bom.Revision, order.RoutingId, RoutingRevision = order.Routing.Revision,
                order.PlannedQuantity, order.ReceivedQuantity, order.Status, order.PlannedStartDate, order.PlannedFinishDate,
                order.ActualStartDate, order.ActualFinishDate, order.ResponsibleEmployeeId,
                Components = order.ProductionOrderComponents.OrderBy(component => component.BomLine.LineNo).Select(component => new
                {
                    component.ComponentItemId, component.BomLine.ComponentItem.ItemCode, component.BomLine.ComponentItem.ItemName,
                    component.BomLine.ComponentItem.UnitCode, component.RequiredQuantity, component.IssuedQuantity,
                }).ToList(),
                Operations = order.ProductionOrderOperations.OrderBy(operation => operation.RoutingOperation.OperationNo).Select(operation => new
                {
                    operation.ProductionOrderOperationId, operation.RoutingOperation.OperationNo, operation.RoutingOperation.OperationName,
                    operation.RoutingOperation.WorkCenter.WorkCenterCode, operation.PlannedSetupMinutes, operation.PlannedRunMinutes,
                    operation.Status, operation.OperatorId,
                }).ToList(),
            })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new ErpException(ManufacturingErrors.ProductionOrderNotFound, orderId);
        var extra = order.Status == OrderStatus.Cancelled ? [] : await SplitExtraAsync(order.ProductionPlanLineId, order.BomId, cancellationToken);
        return new ProductionOrderDetails(
            order.ProductionOrderId, order.OrderNo, order.ProductionPlanId, order.PlanNo, order.PlanStatus, Plans.PlanStatus.Label(order.PlanStatus),
            order.ProductionPlanLineId, order.ItemId, order.ItemCode,
            order.ItemName, order.UnitCode, Labels.Unit(order.UnitCode), order.BomId, order.BomRevision, order.RoutingId, order.RoutingRevision,
            order.PlannedQuantity, order.ReceivedQuantity, order.Status, OrderStatus.Label(order.Status),
            order.PlannedStartDate, order.PlannedFinishDate, order.ActualStartDate, order.ActualFinishDate, order.ResponsibleEmployeeId,
            [.. order.Components.Select(component => new OrderComponentDetails(
                component.ComponentItemId, component.ItemCode, component.ItemName, component.UnitCode, Labels.Unit(component.UnitCode),
                component.RequiredQuantity, component.IssuedQuantity, extra.GetValueOrDefault(component.ComponentItemId)))],
            [.. order.Operations.Select(operation => new OrderOperationDetails(
                operation.ProductionOrderOperationId, operation.OperationNo, operation.OperationName, operation.WorkCenterCode,
                operation.PlannedSetupMinutes, operation.PlannedRunMinutes, operation.Status, OrderStatus.OperationLabel(operation.Status), operation.OperatorId))]);
    }

    /// <summary>Per component, what splitting the plan line into its orders adds to what they require (MFG-15).</summary>
    private async Task<Dictionary<int, decimal>> SplitExtraAsync(int planLineId, int bomId, CancellationToken cancellationToken)
    {
        var orders = await db.OrdersOfLineAsync(planLineId, bomId, cancellationToken);
        if (orders.Count < 2)
        {
            return [];
        }
        var parts = await db.BomLines.AsNoTracking().Where(part => part.BomId == bomId)
            .Include(part => part.ComponentItem).Include(part => part.Bom)
            .ToListAsync(cancellationToken);
        var fractions = await db.UnitOfMeasures.AsNoTracking().ToDictionaryAsync(unit => unit.UnitCode, unit => unit.AllowsFractions, cancellationToken);
        return parts.ToDictionary(part => part.ComponentItemId, part => LineMaterial.Extra(orders, part, part.Bom.BaseQuantity, fractions));
    }
}

/// <summary>
/// HR-7, for HR: the production orders an employee is responsible for that aren't finished, so they're handed over
/// (PUT /api/production-orders/{id}/responsible) before the employee leaves.
/// </summary>
internal sealed class OpenProductionOrders(ManufacturingDbContext db) : IProductionOrderQueries
{
    public Task<string?> FindSalesCancellationBlockAsync(int salesOrderId, CancellationToken cancellationToken) =>
        db.ProductionPlanLines.AsNoTracking()
            .Where(line => line.SalesOrderLine != null && line.SalesOrderLine.OrderId == salesOrderId)
            .Where(line => line.ProductionPlan.Status != "CLOSED"
                || line.ProductionOrders.Any(order => order.ReceivedQuantity > 0
                    || ProductionOrderStatus.Unfinished.Contains(order.Status)))
            .OrderBy(line => line.ProductionPlan.PlanNo)
            .Select(line => line.ProductionPlan.PlanNo)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<OpenProductionOrder>> OpenOrdersForAsync(int employeeId, CancellationToken cancellationToken) =>
        await db.ProductionOrders.AsNoTracking()
            .Where(order => order.ResponsibleEmployeeId == employeeId && ProductionOrderStatus.Unfinished.Contains(order.Status))
            .OrderBy(order => order.OrderNo)
            .Select(order => new OpenProductionOrder(order.ProductionOrderId, order.OrderNo, order.Status))
            .ToListAsync(cancellationToken);
}
