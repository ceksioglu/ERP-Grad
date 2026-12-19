using Erp.Manufacturing.Data;
using Erp.Manufacturing.Features.Orders;
using Erp.Shared.Queries;
using Erp.Shared.Resources;

namespace Erp.Manufacturing.Features.Reports;

/// <summary>The two kinds of late production order.</summary>
public static class LateKind
{
    /// <summary>Planned, released or in progress, and its planned finish has passed.</summary>
    public const string Overdue = "OVERDUE";

    /// <summary>Completed after its planned finish.</summary>
    public const string FinishedLate = "FINISHED_LATE";

    public static string Label(string kind) => Labels.Get("late_order_kind", kind);
}

/// <summary>A production order that is late. Finished means made and received into stock, not delivered to the customer.</summary>
/// <param name="Kind">OVERDUE: planned, released or in progress, past its planned finish. FINISHED_LATE: completed after its planned finish.</param>
/// <param name="KindLabel">The kind, in the caller's language.</param>
/// <param name="DaysLate">Days from the planned finish: to today if overdue, to the day it was completed if finished late.</param>
/// <param name="ProductionOrderId">The order's id.</param>
/// <param name="OrderNo">The order's number.</param>
/// <param name="Status">The order's status now, such as IN_PROGRESS.</param>
/// <param name="StatusLabel">The status, in the caller's language.</param>
/// <param name="ItemId">The item it makes.</param>
/// <param name="ItemCode">That item's code.</param>
/// <param name="ItemName">That item's name.</param>
/// <param name="UnitCode">The item's unit, such as PIECE.</param>
/// <param name="UnitLabel">The unit, in the caller's language.</param>
/// <param name="PlannedQuantity">How much the order makes.</param>
/// <param name="ReceivedQuantity">How much of it has been received into stock.</param>
/// <param name="PlannedStartDate">The planned start.</param>
/// <param name="PlannedFinishDate">The planned finish, which it's late against.</param>
/// <param name="ActualStartDate">The day it started, if it has.</param>
/// <param name="ActualFinishDate">The day it was completed, if it has been.</param>
/// <param name="ResponsibleId">The employee responsible for the order.</param>
/// <param name="ResponsibleNo">That employee's number.</param>
/// <param name="ResponsibleName">That employee's name.</param>
public sealed record LateOrderRow(
    string Kind, string KindLabel, int DaysLate,
    int ProductionOrderId, string OrderNo, string Status, string StatusLabel,
    int ItemId, string ItemCode, string ItemName, string UnitCode, string UnitLabel,
    decimal PlannedQuantity, decimal ReceivedQuantity,
    DateOnly PlannedStartDate, DateOnly PlannedFinishDate, DateOnly? ActualStartDate, DateOnly? ActualFinishDate,
    int ResponsibleId, string ResponsibleNo, string ResponsibleName);

/// <summary>Reads the late production orders: database/reports/p2m/late-orders.sql.</summary>
public sealed class LateOrderQueries(ManufacturingDbContext db, TimeProvider time)
{
    private static readonly ReportFile Report = new("late-orders.sql");

    /// <summary>Late orders, most days late first. Today comes from the API's clock, as everywhere else.</summary>
    public Task<Paged<LateOrderRow>> ListAsync(
        string? kind, int? itemId, int? responsibleId, DateOnly? from, DateOnly? to, PageRequest paging, CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        return Report.PageAsync(db,
            [ReportArguments.Day(today), ReportArguments.Text(kind), ReportArguments.Id(itemId), ReportArguments.Id(responsibleId), ReportArguments.Day(from), ReportArguments.Day(to)],
            paging, row => new LateOrderRow(
                row.Get<string>("kind"), LateKind.Label(row.Get<string>("kind")), row.Get<int>("days_late"),
                row.Get<int>("production_order_id"), row.Get<string>("order_no"), row.Get<string>("status"), OrderStatus.Label(row.Get<string>("status")),
                row.Get<int>("item_id"), row.Get<string>("item_code"), row.Get<string>("item_name"), row.Get<string>("unit_code"), Labels.Unit(row.Get<string>("unit_code")),
                row.Get<decimal>("planned_quantity"), row.Get<decimal>("received_quantity"),
                row.Get<DateOnly>("planned_start_date"), row.Get<DateOnly>("planned_finish_date"),
                row.GetValueOrNull<DateOnly>("actual_start_date"), row.GetValueOrNull<DateOnly>("actual_finish_date"),
                row.Get<int>("responsible_id"), row.Get<string>("responsible_no"), row.Get<string>("responsible_name")),
            cancellationToken);
    }
}
