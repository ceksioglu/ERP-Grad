using System.Globalization;
using Erp.Sales.Data;
using Erp.Sales.Errors;
using Erp.Shared.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;

namespace Erp.Sales.Features.Reports;

public sealed record WeeklySalesReportRow(DateOnly OrderedOn, string OrderNo, string CurrencyCode, int LineCount, decimal NetOrderValue);
public sealed record WeeklySalesCurrencyTotal(string CurrencyCode, long OrderCount, decimal NetOrderValue);
public sealed record WeeklySalesReport(DateOnly WeekStart, DateOnly WeekEndExclusive,
    IReadOnlyList<WeeklySalesReportRow> Rows, IReadOnlyList<WeeklySalesCurrencyTotal> Totals);

public sealed class WeeklySalesReportQueries(SalesDbContext db, TimeProvider time)
{
    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
    private const string IsoDate = "yyyy-MM-dd";

    private static readonly Lazy<string> Sql = new(() =>
    {
        using var stream = typeof(WeeklySalesReportQueries).Assembly
            .GetManifestResourceStream("Erp.Sales.Reports.weekly_sales.sql")
            ?? throw new InvalidOperationException("The weekly Sales report SQL isn't embedded.");
        using var reader = new StreamReader(stream);
        var script = reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal);
        const string beginMarker = "\n-- BEGIN SHARED QUERY\n";
        var begin = script.IndexOf(beginMarker, StringComparison.Ordinal);
        var end = script.IndexOf("\n\\bind ", StringComparison.Ordinal);
        if (begin < 0 || end <= begin + beginMarker.Length)
            throw new InvalidOperationException("The weekly Sales report SQL markers are missing.");
        return script[(begin + beginMarker.Length)..end];
    });

    public async Task<WeeklySalesReport> RunAsync(string? requestedWeek, CancellationToken ct)
    {
        var start = WeekStart(requestedWeek);
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var command = new NpgsqlCommand(Sql.Value, connection);
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = start });
            if (db.Database.CurrentTransaction?.GetDbTransaction() is NpgsqlTransaction transaction)
                command.Transaction = transaction;

            var rows = new List<WeeklySalesReportRow>();
            var totals = new List<WeeklySalesCurrencyTotal>();
            string? previousCurrency = null;
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var currency = reader.GetString(2);
                rows.Add(new WeeklySalesReportRow(
                    DateOnly.ParseExact(reader.GetString(0), IsoDate, CultureInfo.InvariantCulture),
                    reader.GetString(1), currency, reader.GetInt32(3), reader.GetDecimal(4)));
                if (!string.Equals(previousCurrency, currency, StringComparison.Ordinal))
                {
                    totals.Add(new WeeklySalesCurrencyTotal(currency, reader.GetInt64(5), reader.GetDecimal(6)));
                    previousCurrency = currency;
                }
            }
            return new WeeklySalesReport(start, start.AddDays(7), rows, totals);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private DateOnly WeekStart(string? requested)
    {
        if (requested is null)
        {
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), Istanbul).DateTime);
            return today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        }
        if (!DateOnly.TryParseExact(requested, IsoDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            || day.Year is < 2000 or > 2099 || day.DayOfWeek != DayOfWeek.Monday)
            throw new ErpException(SalesErrors.InvalidReportWeek);
        return day;
    }
}
