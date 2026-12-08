using Erp.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace Erp.Core.Features.MasterData;

/// <summary>The numbered series the backend hands out: customers M-0001, suppliers T-0001, employees E-0001.</summary>
internal enum NumberSeries
{
    Customer,
    Supplier,
    Employee,
}

internal static class Numbering
{
    private static readonly Dictionary<NumberSeries, (string Prefix, string Sql)> Series = new()
    {
        [NumberSeries.Customer] = ("M", """SELECT coalesce(max(substring(customer_code from '^M-([0-9]+)$')::int), 0) AS "Value" FROM core.customer"""),
        [NumberSeries.Supplier] = ("T", """SELECT coalesce(max(substring(supplier_code from '^T-([0-9]+)$')::int), 0) AS "Value" FROM core.supplier"""),
        [NumberSeries.Employee] = ("E", """SELECT coalesce(max(substring(employee_no from '^E-([0-9]+)$')::int), 0) AS "Value" FROM core.employee"""),
    };

    /// <summary>
    /// The next number in a series: one more than the highest so far, such as M-0007. A lock on the series, held
    /// until the command ends, makes two creates at once take turns, so they never get the same number.
    /// </summary>
    public static async Task<string> NextNumberAsync(this CoreDbContext core, NumberSeries series, CancellationToken cancellationToken)
    {
        var (prefix, sql) = Series[series];
        await core.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext({"core.numbering." + series}))", cancellationToken);
        var last = await core.Database.SqlQueryRaw<int>(sql).SingleAsync(cancellationToken);
        return $"{prefix}-{last + 1:D4}";
    }
}
