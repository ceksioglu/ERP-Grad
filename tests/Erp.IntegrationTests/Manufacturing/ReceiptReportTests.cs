using System.Net;
using System.Net.Http.Json;
using Erp.IntegrationTests.Infrastructure;
using Erp.Manufacturing.Features.Orders;
using Erp.Shared.Queries;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Manufacturing;

/// <summary>The report of finished goods received from production: GET /api/production-receipts.</summary>
public sealed class ReceiptReportTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const int Main = 1; // DEPO-ANA
    private static readonly DateOnly Started = new(2026, 12, 1);

    private readonly HttpClient production = api.LoginAs(ErpRoles.Production);
    private readonly HttpClient admin = api.LoginAs(ErpRoles.Admin);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>An order for 4 tables, started on 1 December 2026 with all its material issued.</summary>
    private async Task<(ProductionData.Factory Factory, ProductionOrderDetails Order)> OrderAsync()
    {
        var factory = await api.ApprovedPlanAsync(admin, production);
        await production.CountAsync(Main, factory.Screws.ItemId, 10, new DateOnly(2026, 10, 1));
        await production.CountAsync(Main, factory.Wood.ItemId, 2, new DateOnly(2026, 10, 1));
        var order = await (await production.CreateOrderAsync(factory.LineId, 4)).ReadAsync<ProductionOrderDetails>();
        await (await production.OrderActionAsync(order.ProductionOrderId, "release")).ReadAsync<ProductionOrderDetails>();
        await (await production.OrderActionAsync(order.ProductionOrderId, "start", Started)).ReadAsync<ProductionOrderDetails>();
        foreach (var (item, quantity) in new[] { (factory.Screws.ItemId, 2m), (factory.Wood.ItemId, 0.44m) })
        {
            await (await production.PostWithKeyAsync($"/api/production-orders/{order.ProductionOrderId}/material-issues",
                new MaterialRequest(item, Main, quantity, Started))).ReadAsync<MaterialPosted>();
        }
        return (factory, order);
    }

    private async Task<ReceiptPosted> ReceiveAsync(ProductionOrderDetails order, decimal quantity, DateOnly on, string? notes = null) =>
        await (await production.PostWithKeyAsync($"/api/production-orders/{order.ProductionOrderId}/receipts", new ReceiptRequest(Main, quantity, on, null, notes)))
            .ReadAsync<ReceiptPosted>();

    private async Task<Paged<ProductionReceiptRow>> ReportAsync(string filter, HttpClient? reader = null) =>
        (await (reader ?? production).GetFromJsonAsync<Paged<ProductionReceiptRow>>($"/api/production-receipts?{filter}", Cancel))!;

    [Fact]
    public async Task A_receipt_entered_shows_in_the_report_as_it_was_entered()
    {
        var (factory, order) = await OrderAsync();

        var posted = await ReceiveAsync(order, 3, new DateOnly(2026, 12, 5), "No scratches");
        var row = Assert.Single((await ReportAsync($"productionOrderId={order.ProductionOrderId}")).Items);

        Assert.Equal((posted.ProductionReceiptId, posted.MovementId, new DateOnly(2026, 12, 5), "No scratches"), (row.ProductionReceiptId, row.MovementId, row.ReceivedOn, row.Notes));
        Assert.Equal((order.ProductionOrderId, order.OrderNo, "IN_PROGRESS", "In progress"), (row.ProductionOrderId, row.OrderNo, row.OrderStatus, row.OrderStatusLabel));
        Assert.Equal((factory.Table.ItemId, factory.Table.ItemCode, factory.Table.ItemName, "PIECE", "Piece"), (row.ItemId, row.ItemCode, row.ItemName, row.UnitCode, row.UnitLabel));
        Assert.Equal((Main, "DEPO-ANA"), (row.LocationId, row.LocationCode));
        Assert.Equal((3m, 4m, 3m, 1m), (row.Quantity, row.PlannedQuantity, row.ReceivedSoFar, row.Remaining));
        Assert.Equal((3, await api.QueryAsync<string>("SELECT employee_no FROM core.employee WHERE employee_id = 3")), (row.InspectedById, row.InspectedByNo)); // whoever signed in
    }

    [Fact]
    public async Task Each_receipt_counts_up_to_itself_whatever_days_are_shown()
    {
        var (_, order) = await OrderAsync();
        // Entered out of order: the one of 5 December last.
        var second = await ReceiveAsync(order, 1, new DateOnly(2026, 12, 8));
        var third = await ReceiveAsync(order, 1, new DateOnly(2026, 12, 8));
        var first = await ReceiveAsync(order, 2, new DateOnly(2026, 12, 5));

        var all = await ReportAsync($"productionOrderId={order.ProductionOrderId}");
        var laterDays = await ReportAsync($"productionOrderId={order.ProductionOrderId}&from=2026-12-06&to=2026-12-08");
        var oneDay = await ReportAsync($"productionOrderId={order.ProductionOrderId}&from=2026-12-05&to=2026-12-05");

        Assert.Equal([(third.ProductionReceiptId, 4m, 0m), (second.ProductionReceiptId, 3m, 1m), (first.ProductionReceiptId, 2m, 2m)],
            all.Items.Select(row => (row.ProductionReceiptId, row.ReceivedSoFar, row.Remaining)));
        Assert.Equal([(third.ProductionReceiptId, 4m), (second.ProductionReceiptId, 3m)], laterDays.Items.Select(row => (row.ProductionReceiptId, row.ReceivedSoFar)));
        Assert.Equal([(first.ProductionReceiptId, 2m)], oneDay.Items.Select(row => (row.ProductionReceiptId, row.ReceivedSoFar)));
    }

    [Fact]
    public async Task The_report_is_filtered_and_paged()
    {
        var (factory, order) = await OrderAsync();
        var (_, other) = await OrderAsync();
        await ReceiveAsync(order, 1, new DateOnly(2026, 12, 5));
        await ReceiveAsync(order, 1, new DateOnly(2026, 12, 6));
        await ReceiveAsync(other, 1, new DateOnly(2026, 12, 6));

        var ofItem = await ReportAsync($"itemId={factory.Table.ItemId}");
        var secondPage = await ReportAsync($"itemId={factory.Table.ItemId}&page=2&pageSize=1");
        var elsewhere = await ReportAsync($"itemId={factory.Table.ItemId}&locationId=2");

        Assert.Equal(2, ofItem.Total);
        Assert.All(ofItem.Items, row => Assert.Equal(order.OrderNo, row.OrderNo));
        Assert.Equal((2, new DateOnly(2026, 12, 5)), (secondPage.Total, Assert.Single(secondPage.Items).ReceivedOn));
        Assert.Empty(elsewhere.Items);
    }

    [Fact]
    public async Task Anyone_signed_in_reads_it_in_their_language()
    {
        // Sample data: UE-2026-0001 is completed, received on 3 November and inspected by E-0007.
        var order = await api.QueryAsync<int>("SELECT production_order_id FROM production.production_order WHERE order_no = 'UE-2026-0001'");
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/production-receipts?productionOrderId={order}");
        request.Headers.Add("Accept-Language", "tr-TR");

        var response = await api.LoginAs(ErpRoles.Sales).SendAsync(request, Cancel);
        var row = Assert.Single((await response.ReadAsync<Paged<ProductionReceiptRow>>()).Items);
        var anonymous = await api.CreateClient().GetAsync("/api/production-receipts", Cancel);

        Assert.Equal((new DateOnly(2026, 11, 3), "E-0007", "Tamamlandı"), (row.ReceivedOn, row.InspectedByNo, row.OrderStatusLabel));
        Assert.Equal(0m, row.Remaining);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }
}
