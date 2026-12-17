using Erp.Manufacturing.Data;
using Erp.Manufacturing.Errors;
using Erp.Manufacturing.Features.Engineering;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Erp.Shared.Resources;

namespace Erp.Manufacturing.Features.Reports;

/// <summary>For one item, what production planned to finish in the week next to what it received that week.</summary>
/// <param name="ItemId">The item.</param>
/// <param name="ItemCode">That item's code.</param>
/// <param name="ItemName">That item's name.</param>
/// <param name="UnitCode">The item's unit, such as PIECE.</param>
/// <param name="UnitLabel">The unit, in the caller's language.</param>
/// <param name="OrdersDue">Production orders planned to finish in the week, cancelled ones left out.</param>
/// <param name="PlannedQuantity">What those orders make.</param>
/// <param name="Receipts">Receipts from production dated in the week.</param>
/// <param name="ReceivedQuantity">What those receipts brought in, whichever week their order was planned to finish in.</param>
/// <param name="Difference">Received minus planned: below zero, less was made than planned.</param>
public sealed record WeeklyProductionRow(
    int ItemId, string ItemCode, string ItemName, string UnitCode, string UnitLabel,
    int OrdersDue, decimal PlannedQuantity, int Receipts, decimal ReceivedQuantity, decimal Difference);

/// <summary>Reads planned against received production, week by week: database/reports/p2m/weekly-production.sql.</summary>
public sealed class WeeklyProductionQueries(ManufacturingDbContext db)
{
    private static readonly ReportFile Report = new("weekly-production.sql");

    /// <summary>One row per item planned or received in the week, by item code. 400 week_start_not_monday.</summary>
    public Task<Paged<WeeklyProductionRow>> ListAsync(DateOnly weekStart, PageRequest paging, CancellationToken cancellationToken)
    {
        if (weekStart.DayOfWeek != DayOfWeek.Monday)
        {
            throw new ErpException(ManufacturingErrors.WeekStartNotMonday, Quantities.Day(weekStart));
        }
        return Report.PageAsync(db, [ReportArguments.Day(weekStart)], paging, row => new WeeklyProductionRow(
                row.Get<int>("item_id"), row.Get<string>("item_code"), row.Get<string>("item_name"), row.Get<string>("unit_code"), Labels.Unit(row.Get<string>("unit_code")),
                (int)row.Get<long>("orders_due"), row.Get<decimal>("planned_quantity"), (int)row.Get<long>("receipts"), row.Get<decimal>("received_quantity"),
                row.Get<decimal>("difference")),
            cancellationToken);
    }
}
