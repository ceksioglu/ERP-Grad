using System.Globalization;
using Erp.Purchasing.Data;
using Erp.Shared.Resources;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Erp.Purchasing.Features.Receipts;

/// <summary>One receipt line in the goods receipt report.</summary>
public sealed record ReceiptReportRow(
    int ReceiptId, string ReceiptNo, DateOnly ReceivedOn, string OrderNo, string OrderStatus, string SupplierCode, string SupplierName,
    string LocationCode, string DeliveryNoteNo, int LineNo, string ItemCode, string ItemName, decimal AcceptedQuantity,
    decimal RejectedQuantity, string? RejectionReason, int? MovementId, decimal StockQuantityPosted, decimal BilledQuantity,
    decimal ReturnedQuantity, string ReceivedBy, string? InspectedBy)
{
    /// <summary>The order status in the caller's language (purchase_order_status).</summary>
    public string OrderStatusLabel => Labels.Get("purchase_order_status", OrderStatus);
}

/// <summary>
/// The goods receipt report. It runs database/reports/p2p/goods-receipts.sql, the same file a person runs with psql,
/// so the report in the API and the one from psql can't drift apart.
/// </summary>
public sealed class ReceiptReportQueries(PurchasingDbContext db)
{
    private static readonly Lazy<string> Sql = new(() =>
    {
        using var stream = typeof(ReceiptReportQueries).Assembly.GetManifestResourceStream("Erp.Purchasing.Reports.goods-receipts.sql")
            ?? throw new InvalidOperationException("The goods receipt report SQL isn't embedded.");
        using var reader = new StreamReader(stream);
        var text = reader.ReadToEnd();
        var bind = text.IndexOf("\n\\bind ", StringComparison.Ordinal); // the line that binds the psql variables
        return bind < 0 ? text : text[..bind];
    });

    /// <summary>Receipt lines, newest receipt first, at most 500. Every filter is optional.</summary>
    public async Task<IReadOnlyList<ReceiptReportRow>> RunAsync(DateOnly? from, DateOnly? to, int? receiptId, CancellationToken cancellationToken)
    {
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = new NpgsqlCommand(Sql.Value, connection);
            command.Parameters.Add(new NpgsqlParameter { Value = Day(from) });
            command.Parameters.Add(new NpgsqlParameter { Value = Day(to) });
            command.Parameters.Add(new NpgsqlParameter { Value = receiptId?.ToString(CultureInfo.InvariantCulture) ?? "" });
            if (db.Database.CurrentTransaction?.GetDbTransaction() is NpgsqlTransaction transaction)
            {
                command.Transaction = transaction;
            }
            var rows = new List<ReceiptReportRow>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                rows.Add(new ReceiptReportRow(
                    reader.GetInt32(0), reader.GetString(1), reader.GetFieldValue<DateOnly>(2), reader.GetString(3), reader.GetString(4),
                    reader.GetString(5), reader.GetString(6), reader.GetString(7), reader.GetString(8), reader.GetInt32(9), reader.GetString(10),
                    reader.GetString(11), reader.GetDecimal(12), reader.GetDecimal(13), reader.IsDBNull(14) ? null : reader.GetString(14),
                    reader.IsDBNull(15) ? null : reader.GetInt32(15), reader.GetDecimal(16), reader.GetDecimal(17), reader.GetDecimal(18),
                    reader.GetString(19), reader.IsDBNull(20) ? null : reader.GetString(20)));
            }
            return rows;
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private static string Day(DateOnly? day) => day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
}
