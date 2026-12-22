using System.Net;
using System.Net.Http.Json;
using Erp.IntegrationTests.Infrastructure;
using Erp.Manufacturing.Features.Orders;
using Erp.Manufacturing.Features.Reports;
using Erp.Shared.Queries;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Manufacturing;

/// <summary>
/// The weekly production report: GET /api/weekly-production, which runs database/reports/p2m/weekly-production.sql.
/// The orders here are planned for 2001, when the sample data plans nothing, and each test reports its own week.
/// </summary>
public sealed class WeeklyProductionReportTests(ErpApi api) : IClassFixture<ErpApi>
{
    private static readonly DateOnly Monday = new(2001, 1, 8);

    private readonly HttpClient production = api.LoginAs(ErpRoles.Production);
    private readonly HttpClient admin = api.LoginAs(ErpRoles.Admin);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>A table to make in a plan for early 2001, from a BOM in effect from 1 January 2001, with its material counted in stock in 2000.</summary>
    private async Task<ProductionData.Factory> FactoryAsync()
    {
        var factory = await api.ApprovedPlanAsync(admin, production, bomFrom: new DateOnly(2001, 1, 1), planFrom: new DateOnly(2001, 1, 1));
        await production.CountAsync(1, factory.Screws.ItemId, 10, new DateOnly(2000, 12, 1));
        await production.CountAsync(1, factory.Wood.ItemId, 2, new DateOnly(2000, 12, 1));
        return factory;
    }

    /// <summary>An order planned from the given day, due 5 days later.</summary>
    private async Task<ProductionOrderDetails> OrderAsync(ProductionData.Factory factory, decimal quantity, DateOnly start) =>
        await (await production.CreateOrderAsync(factory.LineId, quantity, start)).ReadAsync<ProductionOrderDetails>();

    /// <summary>Releases and starts the order on the given day, with all its material.</summary>
    private async Task StartAsync(ProductionData.Factory factory, ProductionOrderDetails order, DateOnly on)
    {
        await (await production.OrderActionAsync(order.ProductionOrderId, "release")).ReadAsync<ProductionOrderDetails>();
        await (await production.OrderActionAsync(order.ProductionOrderId, "start", on)).ReadAsync<ProductionOrderDetails>();
        await production.IssueAsync(order.ProductionOrderId, factory.Screws.ItemId, order.PlannedQuantity * 0.5m, on);
        await production.IssueAsync(order.ProductionOrderId, factory.Wood.ItemId, order.PlannedQuantity * 0.11m, on);
    }

    private async Task<Paged<WeeklyProductionRow>> ReportAsync(string query, HttpClient? reader = null) =>
        (await (reader ?? production).GetFromJsonAsync<Paged<WeeklyProductionRow>>($"/api/weekly-production?{query}", Cancel))!;

    [Fact]
    public async Task Each_item_shows_what_was_due_that_week_next_to_what_was_received_that_week()
    {
        // A: 4 due on Wednesday, 2 of them received in the week and 1 the week after; 1 received from an order due the
        // week after; a cancelled order due in the week.
        var a = await FactoryAsync();
        var dueThisWeek = await OrderAsync(a, 4, new DateOnly(2001, 1, 5));
        await StartAsync(a, dueThisWeek, new DateOnly(2001, 1, 5));
        await production.ReceiveAsync(dueThisWeek.ProductionOrderId, 2, new DateOnly(2001, 1, 9));
        await production.ReceiveAsync(dueThisWeek.ProductionOrderId, 1, new DateOnly(2001, 1, 15));
        var dueNextWeek = await OrderAsync(a, 2, new DateOnly(2001, 1, 12));
        await StartAsync(a, dueNextWeek, Monday);
        await production.ReceiveAsync(dueNextWeek.ProductionOrderId, 1, new DateOnly(2001, 1, 11));
        var cancelled = await OrderAsync(a, 2, new DateOnly(2001, 1, 6));
        await (await production.OrderActionAsync(cancelled.ProductionOrderId, "cancel")).ReadAsync<ProductionOrderDetails>();
        // B: 3 due in the week, nothing made. C: due the week before, 2 received in this one.
        var b = await FactoryAsync();
        await OrderAsync(b, 3, new DateOnly(2001, 1, 5));
        var c = await FactoryAsync();
        var late = await OrderAsync(c, 2, new DateOnly(2001, 1, 1));
        await StartAsync(c, late, new DateOnly(2001, 1, 2));
        await production.ReceiveAsync(late.ProductionOrderId, 2, new DateOnly(2001, 1, 9));

        var report = await ReportAsync($"weekStart={Monday:yyyy-MM-dd}&pageSize=200");
        var secondPage = await ReportAsync($"weekStart={Monday:yyyy-MM-dd}&page=2&pageSize=1");

        var rows = report.Items.ToDictionary(row => row.ItemId);
        Assert.Equal((1, 4m, 2, 3m, -1m), (rows[a.Table.ItemId].OrdersDue, rows[a.Table.ItemId].PlannedQuantity, rows[a.Table.ItemId].Receipts, rows[a.Table.ItemId].ReceivedQuantity, rows[a.Table.ItemId].Difference));
        Assert.Equal((1, 3m, 0, 0m, -3m), (rows[b.Table.ItemId].OrdersDue, rows[b.Table.ItemId].PlannedQuantity, rows[b.Table.ItemId].Receipts, rows[b.Table.ItemId].ReceivedQuantity, rows[b.Table.ItemId].Difference));
        Assert.Equal((0, 0m, 1, 2m, 2m), (rows[c.Table.ItemId].OrdersDue, rows[c.Table.ItemId].PlannedQuantity, rows[c.Table.ItemId].Receipts, rows[c.Table.ItemId].ReceivedQuantity, rows[c.Table.ItemId].Difference));
        Assert.Equal((a.Table.ItemCode, a.Table.ItemName, "PIECE", "Piece"), (rows[a.Table.ItemId].ItemCode, rows[a.Table.ItemId].ItemName, rows[a.Table.ItemId].UnitCode, rows[a.Table.ItemId].UnitLabel));
        // Only these three items had anything due or received that week, and they come by item code.
        Assert.Equal(new[] { a, b, c }.Select(made => made.Table.ItemCode).Order(StringComparer.Ordinal), report.Items.Select(row => row.ItemCode));
        Assert.Equal((3, report.Items[1].ItemId), (secondPage.Total, Assert.Single(secondPage.Items).ItemId));
    }

    [Fact]
    public async Task A_week_without_production_is_empty()
    {
        var report = await ReportAsync("weekStart=2001-03-05");

        Assert.Equal(0, report.Total);
        Assert.Empty(report.Items);
    }

    [Fact]
    public async Task A_week_starts_on_a_Monday()
    {
        var tuesday = await production.GetAsync($"/api/weekly-production?weekStart={Monday.AddDays(1):yyyy-MM-dd}", Cancel);
        var none = await production.GetAsync("/api/weekly-production", Cancel);

        await tuesday.AssertProblemAsync(HttpStatusCode.BadRequest, "week_start_not_monday");
        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
    }

    [Fact]
    public async Task Anyone_signed_in_reads_it_in_their_language()
    {
        var factory = await FactoryAsync();
        await OrderAsync(factory, 1, new DateOnly(2001, 2, 1)); // due Tuesday 6 February 2001
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/weekly-production?weekStart=2001-02-05");
        request.Headers.Add("Accept-Language", "tr-TR");

        var response = await api.LoginAs(ErpRoles.Sales).SendAsync(request, Cancel);
        var row = Assert.Single((await response.ReadAsync<Paged<WeeklyProductionRow>>()).Items);
        var anonymous = await api.CreateClient().GetAsync("/api/weekly-production?weekStart=2001-02-05", Cancel);

        Assert.Equal((factory.Table.ItemId, 1m, "Adet"), (row.ItemId, row.PlannedQuantity, row.UnitLabel));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }
}
