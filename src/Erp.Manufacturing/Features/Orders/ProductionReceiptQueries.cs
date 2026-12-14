using Erp.Manufacturing.Data;
using Erp.Shared.Queries;
using Erp.Shared.Resources;
using Microsoft.EntityFrameworkCore;

namespace Erp.Manufacturing.Features.Orders;

/// <summary>One receipt of finished goods, and how far its order had come with it.</summary>
/// <param name="ProductionReceiptId">The receipt's id.</param>
/// <param name="ReceivedOn">The day the goods were received.</param>
/// <param name="ProductionOrderId">The production order they came from.</param>
/// <param name="OrderNo">That order's number.</param>
/// <param name="OrderStatus">The order's status now, such as IN_PROGRESS.</param>
/// <param name="OrderStatusLabel">The status, in the caller's language.</param>
/// <param name="ItemId">The item received.</param>
/// <param name="ItemCode">That item's code.</param>
/// <param name="ItemName">That item's name.</param>
/// <param name="UnitCode">The item's unit, such as PIECE.</param>
/// <param name="UnitLabel">The unit, in the caller's language.</param>
/// <param name="LocationId">Where the goods went.</param>
/// <param name="LocationCode">That location's code.</param>
/// <param name="LocationName">That location's name.</param>
/// <param name="Quantity">How much was received.</param>
/// <param name="PlannedQuantity">How much the order makes.</param>
/// <param name="ReceivedSoFar">How much of the order had been received with this receipt, counted by day and then in the order entered.</param>
/// <param name="Remaining">Planned less received so far.</param>
/// <param name="InspectedById">The employee who inspected the goods.</param>
/// <param name="InspectedByNo">That employee's number.</param>
/// <param name="InspectedByName">That employee's name.</param>
/// <param name="Notes">What the inspection found.</param>
/// <param name="MovementId">The receipt's stock movement.</param>
public sealed record ProductionReceiptRow(
    int ProductionReceiptId, DateOnly ReceivedOn,
    int ProductionOrderId, string OrderNo, string OrderStatus, string OrderStatusLabel,
    int ItemId, string ItemCode, string ItemName, string UnitCode, string UnitLabel,
    int LocationId, string LocationCode, string LocationName,
    decimal Quantity, decimal PlannedQuantity, decimal ReceivedSoFar, decimal Remaining,
    int? InspectedById, string? InspectedByNo, string? InspectedByName, string? Notes, int MovementId);

/// <summary>Reads what production has delivered into stock.</summary>
public sealed class ProductionReceiptQueries(ManufacturingDbContext db)
{
    /// <summary>
    /// Receipts, the latest day first, filtered by day, order, item and location. Each counts the order's receipts up to
    /// itself, so the filters go around the query: a range of days leaves earlier receipts out of the list, not the count.
    /// </summary>
    public async Task<Paged<ProductionReceiptRow>> ListAsync(
        DateOnly? from, DateOnly? to, int? productionOrderId, int? itemId, int? locationId, PageRequest paging, CancellationToken cancellationToken)
    {
        var page = await db.Database.SqlQuery<ProductionReceiptRow>(
                $"""
                SELECT receipt.production_receipt_id AS "ProductionReceiptId", movement.moved_on AS "ReceivedOn",
                       made.production_order_id AS "ProductionOrderId", made.order_no AS "OrderNo",
                       made.status AS "OrderStatus", '' AS "OrderStatusLabel",
                       item.item_id AS "ItemId", item.item_code AS "ItemCode", item.item_name AS "ItemName",
                       item.unit_code AS "UnitCode", '' AS "UnitLabel",
                       place.location_id AS "LocationId", place.location_code AS "LocationCode", place.location_name AS "LocationName",
                       receipt.quantity AS "Quantity", made.planned_quantity AS "PlannedQuantity",
                       sum(receipt.quantity) OVER so_far AS "ReceivedSoFar",
                       made.planned_quantity - sum(receipt.quantity) OVER so_far AS "Remaining",
                       inspector.employee_id AS "InspectedById", inspector.employee_no AS "InspectedByNo",
                       inspector.first_name || ' ' || inspector.last_name AS "InspectedByName",
                       receipt.notes AS "Notes", receipt.movement_id AS "MovementId"
                FROM production.production_receipt receipt
                JOIN production.production_order made ON made.production_order_id = receipt.production_order_id
                JOIN inventory.stock_movement movement ON movement.movement_id = receipt.movement_id
                JOIN inventory.stock_location place ON place.location_id = receipt.location_id
                JOIN core.item item ON item.item_id = receipt.item_id
                LEFT JOIN core.employee inspector ON inspector.employee_id = receipt.inspected_by
                WINDOW so_far AS (PARTITION BY receipt.production_order_id ORDER BY movement.moved_on, receipt.production_receipt_id)
                """)
            .Where(row => (from == null || row.ReceivedOn >= from)
                          && (to == null || row.ReceivedOn <= to)
                          && (productionOrderId == null || row.ProductionOrderId == productionOrderId)
                          && (itemId == null || row.ItemId == itemId)
                          && (locationId == null || row.LocationId == locationId))
            .OrderByDescending(row => row.ReceivedOn).ThenByDescending(row => row.ProductionReceiptId)
            .ToPageAsync(paging, cancellationToken);
        return new Paged<ProductionReceiptRow>(
            [.. page.Items.Select(row => row with { OrderStatusLabel = OrderStatus.Label(row.OrderStatus), UnitLabel = Labels.Unit(row.UnitCode) })],
            page.Page, page.PageSize, page.Total);
    }
}
