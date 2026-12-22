using System.Net;
using System.Net.Http.Json;
using Erp.Core.Features.Items;
using Erp.IntegrationTests.Infrastructure;
using Erp.IntegrationTests.Manufacturing;
using Erp.Manufacturing.Features.Orders;
using Erp.Sales.Features.Adjustments;
using Erp.Sales.Features.Invoices;
using Erp.Sales.Features.Orders;
using Erp.Sales.Features.Payments;
using Erp.Shared.Queries;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Sales;

/// <summary>
/// SAL-16: a table has its own serial number, so a shipment names the tables it sends. They leave stock with it, are
/// invoiced and paid like anything else, and the same ones come back when the shipment is reversed.
/// </summary>
[Trait("Rule", "SAL-16")]
public sealed class SerializedShipmentTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const int Main = 1; // DEPO-ANA
    private static readonly DateOnly Started = new(2026, 12, 1);
    private static readonly DateOnly Received = new(2026, 12, 5);

    private readonly HttpClient sales = api.LoginAs(ErpRoles.Sales);
    private readonly HttpClient production = api.LoginAs(ErpRoles.Production);
    private readonly HttpClient admin = api.LoginAs(ErpRoles.Admin);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    private sealed record Sold(int OrderId, int LineId, int ItemId);

    [Fact]
    public async Task Tables_from_production_are_shipped_by_serial_number_invoiced_and_paid()
    {
        var sold = await SoldAsync(3, "T-1", "T-2", "T-3");
        var before = await LineAsync(sold);
        Assert.True(before.IsSerialized && before.CanShip && !before.CanInvoice);

        var shipped = await (await ShipAsync(sold, "T-3", " T-1 ")).ReadAsync<ShipmentDocumentView>(); // spaces don't matter

        Assert.Equal(["T-1", "T-3"], await SerialsAsync($"shipmentId={shipped.ShipmentId}&status=SHIPPED"));
        Assert.Equal(["T-2"], await SerialsAsync($"itemId={sold.ItemId}&locationId={Main}"));
        Assert.Equal(1m, await api.StockAsync(Main, sold.ItemId));
        var after = await LineAsync(sold);
        Assert.Equal((2m, 1m, 2m, true, true),
            (after.ShippedQuantity, after.RemainingToShipQuantity, after.AvailableToInvoiceQuantity, after.CanShip, after.CanInvoice));

        var invoice = await (await sales.PostWithKeyAsync($"/api/sales-orders/{sold.OrderId}/invoices",
            new InvoiceInput($"INV-{EngineeringData.NewCode()}", Today, Today.AddDays(30), [new(sold.LineId, 2)]))).ReadAsync<InvoiceView>();
        Assert.Equal((200m, 40m, 240m), (invoice.SubtotalAmount, invoice.TaxAmount, invoice.TotalAmount));
        var paid = await (await sales.PostWithKeyAsync($"/api/sales-orders/{sold.OrderId}/invoices/{invoice.InvoiceId}/payments",
            new PaymentInput($"PAY-{EngineeringData.NewCode()}", Today, invoice.TotalAmount))).ReadAsync<PaymentReceipt>();
        Assert.Equal(0m, paid.BalanceDue);
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task A_refused_serial_number_ships_nothing()
    {
        var sold = await SoldAsync(4, "T-1", "T-2");
        var document = await ShipmentApi.PrepareAsync(sales, sold.OrderId, sold.LineId, Main, 1);

        await RefusedAsync(HttpStatusCode.BadRequest, "serial_numbers_mismatch"); // none named
        await RefusedAsync(HttpStatusCode.BadRequest, "serial_numbers_mismatch", "T-1", "T-2");
        await RefusedAsync(HttpStatusCode.Conflict, "item_unit_not_in_stock", "T-9");

        // Nothing was saved, so the same document still ships the right table.
        await (await CompleteAsync(document, "T-2")).ReadAsync<ShipmentDocumentView>();
        var next = await ShipmentApi.PrepareAsync(sales, sold.OrderId, sold.LineId, Main, 1);
        await (await CompleteAsync(next, "T-2")).AssertProblemAsync(HttpStatusCode.Conflict, "item_unit_not_in_stock"); // it left already
        Assert.Equal(["T-1"], await SerialsAsync($"itemId={sold.ItemId}&locationId={Main}"));
        await api.AssertConsistentAsync();

        async Task RefusedAsync(HttpStatusCode status, string code, params string[] serials)
        {
            using var refused = await CompleteAsync(document, serials);
            await refused.AssertProblemAsync(status, code);
            Assert.Equal(2m, await api.StockAsync(Main, sold.ItemId));
            Assert.Equal(0m, (await LineAsync(sold)).ShippedQuantity);
        }
    }

    [Theory]
    [Trait("Rule", "CORE-6")]
    [InlineData(true)]
    [InlineData(false)] // a chair has no serial number, but there's no half chair either
    public async Task Half_a_piece_cannot_be_prepared(bool serialized)
    {
        var sold = serialized
            ? await SoldAsync(2, "T-1", "T-2")
            : await OrderAsync(await api.QueryAsync<int>("SELECT item_id FROM core.item WHERE item_code = 'MM-0002'"), 2);

        using var refused = await sales.PostWithKeyAsync(ShipmentApi.Documents(sold.OrderId),
            new PrepareShipmentInput(sold.LineId, Main, ShipmentApi.SeededSalesEmployee, 0.5m));

        await refused.AssertProblemAsync(HttpStatusCode.BadRequest, "fractional_quantity");
        Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM sales.shipment_document WHERE order_id = $1", sold.OrderId));
    }

    [Fact]
    [Trait("Rule", "CORE-6")]
    public async Task Each_unit_with_a_serial_number_is_whole_even_when_it_is_sold_by_weight()
    {
        var item = await (await admin.PostAsJsonAsync("/api/items", new ItemRequest(
            EngineeringData.NewCode(), "Bronze statue", null, "FINISHED_GOOD", "KG", false, true, false, true, true, null, 100m, null, null), Cancel)).ReadAsync<ItemDetails>();
        var sold = await OrderAsync(item.ItemId, 2);

        using var refused = await sales.PostWithKeyAsync(ShipmentApi.Documents(sold.OrderId),
            new PrepareShipmentInput(sold.LineId, Main, ShipmentApi.SeededSalesEmployee, 0.5m));

        await refused.AssertProblemAsync(HttpStatusCode.BadRequest, "fractional_quantity");
        Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM sales.shipment_document WHERE order_id = $1", sold.OrderId));
        await ShipmentApi.PrepareAsync(sales, sold.OrderId, sold.LineId, Main, 1); // a whole one is fine
    }

    [Fact]
    public async Task Items_without_serial_numbers_refuse_them()
    {
        var chair = await api.QueryAsync<int>("SELECT item_id FROM core.item WHERE item_code = 'MM-0002'");
        await production.CountAsync(Main, chair, 5);
        var sold = await OrderAsync(chair, 1);
        var document = await ShipmentApi.PrepareAsync(sales, sold.OrderId, sold.LineId, Main, 1);

        using var refused = await CompleteAsync(document, "T-1");

        await refused.AssertProblemAsync(HttpStatusCode.BadRequest, "serial_numbers_not_allowed");
        Assert.Equal(5m, await api.StockAsync(Main, chair));
    }

    [Fact]
    public async Task Reversing_a_shipment_puts_the_same_tables_back_and_they_can_be_shipped_again()
    {
        var sold = await SoldAsync(2, "T-1", "T-2");
        var shipped = await (await ShipAsync(sold, "T-1", "T-2")).ReadAsync<ShipmentDocumentView>();

        using var reversal = await sales.PostWithKeyAsync(
            $"/api/sales-orders/{sold.OrderId}/shipments/{shipped.ShipmentId}/reversal", new ShipmentReversalInput("Wrong truck"));

        Assert.Equal(HttpStatusCode.OK, reversal.StatusCode);
        Assert.Equal(["T-1", "T-2"], await SerialsAsync($"itemId={sold.ItemId}&locationId={Main}&status=IN_STOCK"));
        Assert.Equal(2m, await api.StockAsync(Main, sold.ItemId));
        await (await ShipAsync(sold, "T-2")).ReadAsync<ShipmentDocumentView>();
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Two_shipments_at_once_never_send_the_same_table()
    {
        var sold = await SoldAsync(4, "T-1", "T-2");
        var other = await OrderAsync(sold.ItemId, 4);
        var first = await ShipmentApi.PrepareAsync(sales, sold.OrderId, sold.LineId, Main, 1);
        var second = await ShipmentApi.PrepareAsync(sales, other.OrderId, other.LineId, Main, 1);

        var both = await Task.WhenAll(CompleteAsync(first, "T-1"), CompleteAsync(second, "T-1"));

        Assert.Single(both, response => response.IsSuccessStatusCode);
        await Assert.Single(both, response => !response.IsSuccessStatusCode).AssertProblemAsync(HttpStatusCode.Conflict, "item_unit_not_in_stock");
        Assert.Equal(["T-2"], await SerialsAsync($"itemId={sold.ItemId}&locationId={Main}"));
        await api.AssertConsistentAsync();
    }

    /// <summary>Tables with these serial numbers, made by a production order, and a confirmed customer order for them.</summary>
    private async Task<Sold> SoldAsync(decimal quantity, params string[] serials)
    {
        var factory = await api.ApprovedPlanAsync(admin, production, serializedTables: true);
        await production.CountAsync(Main, factory.Screws.ItemId, 10, new DateOnly(2026, 10, 1));
        await production.CountAsync(Main, factory.Wood.ItemId, 2, new DateOnly(2026, 10, 1));
        var order = await (await production.CreateOrderAsync(factory.LineId, 4)).ReadAsync<ProductionOrderDetails>();
        await (await production.OrderActionAsync(order.ProductionOrderId, "release")).ReadAsync<ProductionOrderDetails>();
        await (await production.OrderActionAsync(order.ProductionOrderId, "start", Started)).ReadAsync<ProductionOrderDetails>();
        await production.IssueAsync(order.ProductionOrderId, factory.Screws.ItemId, 2, Started);
        await production.IssueAsync(order.ProductionOrderId, factory.Wood.ItemId, 0.44m, Started);
        await (await production.PostWithKeyAsync($"/api/production-orders/{order.ProductionOrderId}/receipts",
            new ReceiptRequest(Main, serials.Length, Received, serials, null))).ReadAsync<ReceiptPosted>();
        return await OrderAsync(factory.Table.ItemId, quantity);
    }

    private async Task<Sold> OrderAsync(int itemId, decimal quantity)
    {
        var line = await api.NewSalesOrderLineAsync(itemId, quantity, orderedOn: Today);
        return new(await api.QueryAsync<int>("SELECT order_id FROM sales.sales_order_line WHERE order_line_id = $1", line), line, itemId);
    }

    private async Task<HttpResponseMessage> ShipAsync(Sold sold, params string[] serials) =>
        await CompleteAsync(await ShipmentApi.PrepareAsync(sales, sold.OrderId, sold.LineId, Main, serials.Length), serials);

    private Task<HttpResponseMessage> CompleteAsync(ShipmentDocumentView document, params string[] serials) =>
        ShipmentApi.CompleteAsync(sales, document, document.PreparedQuantity, Today, serials: serials);

    private async Task<OrderLineProgress> LineAsync(Sold sold) =>
        Assert.Single((await sales.GetFromJsonAsync<OrderDetail>($"/api/sales-orders/{sold.OrderId}", Cancel))!.Lines).Progress!;

    private async Task<string[]> SerialsAsync(string query) => // as Sales reads them: the shipping screen lists them too
        [.. (await sales.GetFromJsonAsync<Paged<ItemUnitDetails>>($"/api/item-units?{query}", Cancel))!.Items.Select(unit => unit.SerialNumber)];
}
