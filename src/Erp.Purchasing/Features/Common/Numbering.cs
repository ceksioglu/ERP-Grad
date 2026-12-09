using Erp.Purchasing.Data;
using Microsoft.EntityFrameworkCore;

namespace Erp.Purchasing.Features.Common;

/// <summary>The numbered series Purchasing hands out, as in the sample data: PR-2026-0006, PO-2026-0006, ...</summary>
internal enum NumberSeries
{
    Requisition,
    Order,
    Receipt,
    Payment,
}

internal static class Numbering
{
    private static readonly Dictionary<NumberSeries, (string Prefix, string Table, string Column)> Series = new()
    {
        [NumberSeries.Requisition] = ("PR", "purchasing.purchase_requisition", "requisition_no"),
        [NumberSeries.Order] = ("PO", "purchasing.purchase_order", "order_no"),
        [NumberSeries.Receipt] = ("GR", "purchasing.goods_receipt", "receipt_no"),
        [NumberSeries.Payment] = ("PAY", "purchasing.supplier_payment", "payment_no"),
    };

    /// <summary>
    /// The next number of a series in the document's year: one more than the highest so far, such as PO-2026-0007.
    /// A lock on the series, held until the command ends, makes two creates at once take turns, so they never get
    /// the same number.
    /// </summary>
    public static async Task<string> NextNumberAsync(this PurchasingDbContext db, NumberSeries series, DateOnly date, CancellationToken cancellationToken)
    {
        var (prefix, table, column) = Series[series];
        var stem = $"{prefix}-{date.Year:D4}-";
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext({"purchasing.numbering." + series}))", cancellationToken);
        // Table and column come from the fixed list above, never from a request.
#pragma warning disable EF1002
        var last = await db.Database.SqlQueryRaw<int>(
            $"""SELECT coalesce(max(substring({column} from '^{stem}([0-9]+)$')::int), 0) AS "Value" FROM {table}""")
            .SingleAsync(cancellationToken);
#pragma warning restore EF1002
        return $"{stem}{last + 1:D4}";
    }
}
