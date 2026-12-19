using Erp.Manufacturing.Data;
using Erp.Manufacturing.Features.Reports;
using Erp.Shared.Queries;
using Erp.Shared.Resources;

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

/// <summary>Reads what production has delivered into stock: database/reports/p2m/production-receipts.sql.</summary>
public sealed class ProductionReceiptQueries(ManufacturingDbContext db)
{
    private static readonly ReportFile Report = new("production-receipts.sql");

    /// <summary>
    /// Receipts, the latest day first, filtered by day, order, item and location. Each counts the order's receipts up to
    /// itself, so the filters go around the count: a range of days leaves earlier receipts out of the list, not the count.
    /// </summary>
    public Task<Paged<ProductionReceiptRow>> ListAsync(
        DateOnly? from, DateOnly? to, int? productionOrderId, int? itemId, int? locationId, PageRequest paging, CancellationToken cancellationToken) =>
        Report.PageAsync(db, [ReportArguments.Day(from), ReportArguments.Day(to), ReportArguments.Id(productionOrderId), ReportArguments.Id(itemId), ReportArguments.Id(locationId)],
            paging, row => new ProductionReceiptRow(
                row.Get<int>("production_receipt_id"), row.Get<DateOnly>("received_on"),
                row.Get<int>("production_order_id"), row.Get<string>("order_no"), row.Get<string>("order_status"), OrderStatus.Label(row.Get<string>("order_status")),
                row.Get<int>("item_id"), row.Get<string>("item_code"), row.Get<string>("item_name"), row.Get<string>("unit_code"), Labels.Unit(row.Get<string>("unit_code")),
                row.Get<int>("location_id"), row.Get<string>("location_code"), row.Get<string>("location_name"),
                row.Get<decimal>("quantity"), row.Get<decimal>("planned_quantity"), row.Get<decimal>("received_so_far"), row.Get<decimal>("remaining"),
                row.GetValueOrNull<int>("inspected_by_id"), row.GetOrNull<string>("inspected_by_no"), row.GetOrNull<string>("inspected_by_name"),
                row.GetOrNull<string>("notes"), row.Get<int>("movement_id")),
            cancellationToken);
}
