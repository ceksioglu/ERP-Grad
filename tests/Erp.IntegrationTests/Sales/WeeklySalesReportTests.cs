using System.Net;
using Erp.IntegrationTests.Infrastructure;
using Erp.Sales.Features.Reports;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Sales;

public sealed class WeeklySalesReportTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const string Report = "/api/weekly-sales";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Seeded_week_matches_the_sql_report()
    {
        using var client = api.LoginAs(ErpRoles.Sales);
        using var response = await client.GetAsync(Report + "?weekStart=2026-10-26", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = await response.ReadAsync<WeeklySalesReport>();
        Assert.Equal(new DateOnly(2026, 10, 26), report.WeekStart);
        Assert.Equal(new DateOnly(2026, 11, 2), report.WeekEndExclusive);
        var row = Assert.Single(report.Rows, r => r.OrderNo == "SO-2026-0003");
        Assert.Equal(("TRY", 1, 9800m), (row.CurrencyCode, row.LineCount, row.NetOrderValue));
        var total = Assert.Single(report.Totals, t => t.CurrencyCode == row.CurrencyCode);
        Assert.Equal(report.Rows.LongCount(r => r.CurrencyCode == row.CurrencyCode), total.OrderCount);
        Assert.Equal(report.Rows.Where(r => r.CurrencyCode == row.CurrencyCode).Sum(r => r.NetOrderValue), total.NetOrderValue);
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Week_boundaries_status_per_line_rounding_and_currency_totals_do_not_drift()
    {
        // Distinct from the sample week. Use synthetic report rows rather than movements:
        // M3 and LT support fractions and the report rounds each extension before adding.
        await api.ExecuteAsync("""
            UPDATE core.item SET is_sellable=true, list_price=1
            WHERE item_code IN ('HM-0001', 'SM-0002');
            WITH orders AS (
                INSERT INTO sales.sales_order (order_no, customer_id, ordered_on, currency_code, status, created_by)
                SELECT v.order_no, (SELECT min(customer_id) FROM core.customer), v.ordered_on,
                       v.currency, v.status, 2
                FROM (VALUES
                    ('REP-MON', DATE '2026-06-01', 'TRY', 'CONFIRMED'),
                    ('REP-SUN', DATE '2026-06-07', 'USD', 'CONFIRMED'),
                    ('REP-NEXT', DATE '2026-06-08', 'TRY', 'CONFIRMED'),
                    ('REP-DRAFT', DATE '2026-06-03', 'TRY', 'DRAFT'),
                    ('REP-CANCEL', DATE '2026-06-04', 'TRY', 'CANCELLED')
                ) v(order_no, ordered_on, currency, status)
                RETURNING order_id, order_no
            )
            INSERT INTO sales.sales_order_line (order_id, line_no, item_id, quantity, unit_price, tax_rate)
            SELECT orders.order_id, lines.line_no, i.item_id, lines.quantity, lines.price, 20
            FROM orders
            JOIN (VALUES
                ('REP-MON', 1, 'HM-0001', 0.005, 1.00),
                ('REP-MON', 2, 'SM-0002', 0.005, 1.00),
                ('REP-SUN', 1, 'HM-0001', 2.000, 3.00),
                ('REP-NEXT', 1, 'HM-0001', 1.000, 5.00),
                ('REP-DRAFT', 1, 'HM-0001', 1.000, 9.00),
                ('REP-CANCEL', 1, 'HM-0001', 1.000, 9.00)
            ) lines(order_no, line_no, item_code, quantity, price) USING (order_no)
            JOIN core.item i USING (item_code);
            """);
        using var client = api.LoginAs(ErpRoles.Sales);
        using var response = await client.GetAsync(Report + "?weekStart=2026-06-01", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = await response.ReadAsync<WeeklySalesReport>();
        Assert.Equal(new[] { "REP-MON", "REP-SUN" }, report.Rows.Select(row => row.OrderNo));
        Assert.Equal(2, report.Rows[0].LineCount);
        Assert.Equal(0.02m, report.Rows[0].NetOrderValue); // 0.005 + 0.005 rounds to 0.02 line by line.
        Assert.Equal(6m, report.Rows[1].NetOrderValue); // Excludes 20% tax.
        Assert.Equal(new[] { new WeeklySalesCurrencyTotal("TRY", 1, 0.02m),
            new WeeklySalesCurrencyTotal("USD", 1, 6m) }, report.Totals);
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Omitted_week_is_the_current_Istanbul_week()
    {
        using var client = api.LoginAs(ErpRoles.Sales);
        var before = IstanbulWeek();
        using var response = await client.GetAsync(Report, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = await response.ReadAsync<WeeklySalesReport>();
        Assert.Contains(report.WeekStart, new[] { before, IstanbulWeek() });
        Assert.Equal(report.WeekStart.AddDays(7), report.WeekEndExclusive);

        static DateOnly IstanbulWeek()
        {
            var local = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul"));
            var day = DateOnly.FromDateTime(local.DateTime);
            return day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
        }
    }

    [Theory]
    [InlineData("2026-10-28")]
    [InlineData("2026-02-30")]
    [InlineData("20261026")]
    [InlineData("2099-W52-1")]
    [InlineData("1999-12-27")]
    [InlineData("")]
    public async Task Invalid_week_rejects_instead_of_shifting_or_defaulting(string value)
    {
        using var client = api.LoginAs(ErpRoles.Sales);
        using var response = await client.GetAsync(Report + "?weekStart=" + Uri.EscapeDataString(value), Ct);
        await response.AssertProblemAsync(HttpStatusCode.BadRequest, "sales_invalid_report_week");
    }

    [Fact]
    public async Task Empty_week_has_no_rows_or_totals_and_requires_sign_in()
    {
        using var anonymous = api.Anonymous();
        using var unauthorized = await anonymous.GetAsync(Report + "?weekStart=2000-01-03", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        using var client = api.LoginAs(ErpRoles.Sales);
        using var response = await client.GetAsync(Report + "?weekStart=2000-01-03", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = await response.ReadAsync<WeeklySalesReport>();
        Assert.Empty(report.Rows);
        Assert.Empty(report.Totals);
    }
}
