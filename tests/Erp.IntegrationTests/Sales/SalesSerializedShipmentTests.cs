using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.Core.Features.ClosedPeriods;
using Erp.Core.Features.Items;
using Erp.IntegrationTests.Infrastructure;
using Erp.IntegrationTests.Manufacturing;
using Erp.Inventory.Features.Locations;
using Erp.Inventory.Features.Transfers;
using Erp.Manufacturing.Features.Orders;
using Erp.Sales.Features.Adjustments;
using Erp.Sales.Features.Invoices;
using Erp.Sales.Features.Orders;
using Erp.Shared.Commands;
using Erp.Shared.Queries;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Sales;

[Trait("Rule", "SAL-16")]
public sealed class SalesSerializedShipmentTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const int Main = 1;
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_numbered_shipment_validates_dispatch_location_and_replays_and_reverses_the_exact_unit()
    {
        using var admin = api.LoginAs(ErpRoles.Admin);
        using var production = api.LoginAs(ErpRoles.Production);
        using var sales = api.LoginAs(ErpRoles.Sales);
        var order = await StartAsync(admin, production);
        var other = await (await admin.PostAsJsonAsync("/api/stock-locations",
            new LocationRequest("S16-" + Guid.NewGuid().ToString("N")[..10], "Sales shelf", "STORE"), Cancel)).ReadAsync<LocationDetails>();
        var mainReceipt = await ReceiveAsync(production, order, Main, "SAL-A", "SAL-B");
        var otherReceipt = await ReceiveAsync(production, order, other.LocationId, "SAL-C");
        var doc = await PrepareAsync(sales, order.ItemId);

        using var wrong = await CompleteAsync(sales, doc, ["SAL-C"]);
        await wrong.AssertProblemAsync(HttpStatusCode.Conflict, "item_unit_elsewhere");
        await AssertPendingAsync(doc, order.ItemId, 2m);
        Assert.Equal(1m, await api.StockAsync(other.LocationId, order.ItemId));

        using var moved = await production.PostWithKeyAsync("/api/stock/transfers",
            new TransferRequest(order.ItemId, other.LocationId, Main, 1, null, null, ["SAL-C"]));
        Assert.Equal(HttpStatusCode.Created, moved.StatusCode);
        Assert.Equal(3m, await api.StockAsync(Main, order.ItemId));
        var key = Guid.NewGuid();
        using var posted = await CompleteAsync(sales, doc, [" SAL-C "], key);
        var shipment = await posted.ReadAsync<ShipmentDocumentView>();
        Assert.Equal(doc.ShipmentNumber, shipment.ShipmentNumber);
        var shipmentId = Assert.IsType<int>(shipment.ShipmentId);
        using var replay = await CompleteAsync(sales, doc, [" SAL-C "], key);
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues(IdempotencyKey.ReplayedHeaderName)));
        Assert.Equal(shipmentId, (await replay.ReadAsync<ShipmentDocumentView>()).ShipmentId);
        var linked = Assert.Single(await UnitsAsync(sales, $"shipmentId={shipmentId}"));
        Assert.Equal(("SAL-C", "SHIPPED", (int?)otherReceipt.ProductionReceiptId, (int?)null, (int?)shipmentId),
            (linked.SerialNumber, linked.Status, linked.ProductionReceiptId, linked.LocationId, linked.ShipmentId));
        Assert.Equal(2m, await api.StockAsync(Main, order.ItemId));
        Assert.Equal(1L, await CountIssuesAsync(order.ItemId));
        Assert.Equal(1m, await api.QueryAsync<decimal>("SELECT shipped_quantity FROM sales.sales_order_line WHERE order_line_id = $1", doc.OrderLineId));

        using var invoice = await sales.PostWithKeyAsync($"/api/sales-orders/{doc.OrderId}/invoices",
            new InvoiceInput("SAL16-INV", Today, Today, [new(doc.OrderLineId, 1m)]));
        await invoice.AssertProblemAsync(HttpStatusCode.Conflict, "sales_invoice_unsupported_shipment");

        var reverseKey = Guid.NewGuid();
        var reversePath = $"/api/sales-orders/{doc.OrderId}/shipments/{shipmentId}/reversal";
        using var reversed = await sales.PostWithKeyAsync(reversePath, new ShipmentReversalInput("Wrong shipment"), reverseKey);
        var reversal = await reversed.ReadAsync<ShipmentReversalView>();
        using var replayReverse = await sales.PostWithKeyAsync(reversePath, new ShipmentReversalInput("Wrong shipment"), reverseKey);
        Assert.Equal("true", Assert.Single(replayReverse.Headers.GetValues(IdempotencyKey.ReplayedHeaderName)));
        Assert.Equal(reversal, await replayReverse.ReadAsync<ShipmentReversalView>());
        var available = await UnitsAsync(sales, $"itemId={order.ItemId}&locationId={Main}&status=IN_STOCK");
        Assert.Equal(["SAL-A", "SAL-B", "SAL-C"], available.Select(unit => unit.SerialNumber));
        var returned = available.Single(unit => unit.SerialNumber == "SAL-C");
        Assert.Equal(((int?)otherReceipt.ProductionReceiptId, (int?)null, (DateOnly?)Today),
            (returned.ProductionReceiptId, returned.ShipmentId, returned.LocatedSince));
        Assert.Equal(mainReceipt.ProductionReceiptId, available[0].ProductionReceiptId);
        Assert.Equal(3m, await api.StockAsync(Main, order.ItemId));
        Assert.Equal(0m, await api.QueryAsync<decimal>("SELECT shipped_quantity FROM sales.sales_order_line WHERE order_line_id = $1", doc.OrderLineId));
        Assert.Equal(1L, await api.QueryAsync<long>("""
            SELECT count(*) FROM inventory.stock_movement
            WHERE reverses_movement_id = (SELECT movement_id FROM sales.shipment WHERE shipment_id = $1)
            """, shipmentId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task A_historical_cutoff_rejects_backdated_numbered_dispatch_and_keeps_next_day_open()
    {
        using var admin = api.LoginAs(ErpRoles.Admin);
        using var production = api.LoginAs(ErpRoles.Production);
        using var sales = api.LoginAs(ErpRoles.Sales);
        var order = await StartAsync(admin, production);
        await ReceiveAsync(production, order, Main, "SAL-CUTOFF");
        var document = await PrepareAsync(sales, order.ItemId);
        var cutoff = Today.AddDays(-1);
        using var close = await admin.PutAsJsonAsync("/api/closed-period", new ClosedPeriodRequest(cutoff), Cancel);
        close.EnsureSuccessStatusCode();

        try
        {
            foreach (var postedOn in new[] { cutoff.AddDays(-1), cutoff })
            {
                using var rejected = await CompleteAsync(sales, document, ["SAL-CUTOFF"], postedOn: postedOn);
                await rejected.AssertProblemAsync(HttpStatusCode.BadRequest, "shipment_posting_date");
                await AssertPendingAsync(document, order.ItemId, 1m);
                Assert.Equal("SAL-CUTOFF", Assert.Single(await UnitsAsync(sales,
                    $"itemId={order.ItemId}&locationId={Main}&status=IN_STOCK")).SerialNumber);
            }

            using var completed = await CompleteAsync(sales, document, ["SAL-CUTOFF"]);
            completed.EnsureSuccessStatusCode();
            var shipment = await completed.ReadAsync<ShipmentDocumentView>();
            var shipmentId = Assert.IsType<int>(shipment.ShipmentId);
            Assert.Equal(0m, await api.StockAsync(Main, order.ItemId));
            Assert.Equal("SAL-CUTOFF", Assert.Single(await UnitsAsync(sales, $"shipmentId={shipmentId}")).SerialNumber);
            using var reversal = await sales.PostWithKeyAsync($"/api/sales-orders/{document.OrderId}/shipments/{shipmentId}/reversal",
                new ShipmentReversalInput("Exact serial returned"));
            reversal.EnsureSuccessStatusCode();
            Assert.Equal(1m, await api.StockAsync(Main, order.ItemId));
            Assert.Equal("SAL-CUTOFF", Assert.Single(await UnitsAsync(sales,
                $"itemId={order.ItemId}&locationId={Main}&status=IN_STOCK")).SerialNumber);
            await api.AssertConsistentAsync();
        }
        finally
        {
            await api.ExecuteAsync("DELETE FROM core.closed_period WHERE closed_through = $1", cutoff);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task A_synthetic_cutoff_rolls_back_serial_dispatch_at_commit(int cutoffDaysAhead)
    {
        using var admin = api.LoginAs(ErpRoles.Admin);
        using var production = api.LoginAs(ErpRoles.Production);
        using var sales = api.LoginAs(ErpRoles.Sales);
        var order = await StartAsync(admin, production);
        await ReceiveAsync(production, order, Main, "SAL-PENDING");
        var pending = await PrepareAsync(sales, order.ItemId);
        var before = Assert.Single(await UnitsAsync(sales, $"itemId={order.ItemId}&locationId={Main}&status=IN_STOCK"));

        // The Admin API cannot close today. Force a stored boundary to test the shared before-commit check
        // with a posting dated on or before that boundary. Remove the fixture for the other tests in this class.
        var cutoff = Today.AddDays(cutoffDaysAhead);
        await api.ExecuteAsync("INSERT INTO core.closed_period (closed_through, closed_by) VALUES ($1, $2)", cutoff, 1);
        try
        {
            using var denied = await CompleteAsync(sales, pending, ["SAL-PENDING"]);
            await denied.AssertProblemAsync(HttpStatusCode.Conflict, "posting_period_closed");
            await AssertPendingAsync(pending, order.ItemId, 1m);
            Assert.Equal(before, Assert.Single(await UnitsAsync(sales, $"itemId={order.ItemId}&locationId={Main}&status=IN_STOCK")));
            await api.AssertConsistentAsync();
        }
        finally
        {
            await api.ExecuteAsync("DELETE FROM core.closed_period WHERE closed_through = $1", cutoff);
        }
    }

    [Fact]
    public async Task Invalid_serial_requests_and_unreconciled_units_leave_the_sales_document_and_stock_unchanged()
    {
        using var admin = api.LoginAs(ErpRoles.Admin);
        using var production = api.LoginAs(ErpRoles.Production);
        using var sales = api.LoginAs(ErpRoles.Sales);
        var order = await StartAsync(admin, production);
        await ReceiveAsync(production, order, Main, "SAL-A", "SAL-B", "SAL-C");
        var doc = await PrepareAsync(sales, order.ItemId, quantity: 2m);
        var cases = new (string[]? Serials, HttpStatusCode Status, string Error, decimal Quantity)[]
        {
            (null, HttpStatusCode.BadRequest, "serial_numbers_mismatch", 1m),
            (["SAL-A", " SAL-A "], HttpStatusCode.BadRequest, "duplicate_serial_number", 2m),
            ([" "], HttpStatusCode.BadRequest, "invalid_serial_number", 1m),
            (["SAL-UNKNOWN"], HttpStatusCode.Conflict, "item_unit_not_in_stock", 1m),
        };
        foreach (var (serials, status, error, quantity) in cases)
        {
            using var response = await CompleteAsync(sales, doc, serials, quantity: quantity);
            await response.AssertProblemAsync(status, error);
            await AssertPendingAsync(doc, order.ItemId, 3m);
        }

        // Migration deliberately leaves an ambiguous unit unlocated; it cannot be guessed from aggregate stock.
        await api.ExecuteAsync("""
            UPDATE production.item_unit SET location_id = NULL, located_since = NULL, production_receipt_id = NULL
            WHERE item_id = $1 AND serial_number = 'SAL-C'
            """, order.ItemId);
        using var legacy = await CompleteAsync(sales, doc, ["SAL-C"]);
        await legacy.AssertProblemAsync(HttpStatusCode.Conflict, "item_unit_location_unknown");
        await AssertPendingAsync(doc, order.ItemId, 3m);
        var unlocated = Assert.Single(await UnitsAsync(sales, $"itemId={order.ItemId}&withoutLocation=true"));
        Assert.Equal("SAL-C", unlocated.SerialNumber);
        Assert.Null(unlocated.ShipmentId);
        // Restore the deliberately inconsistent legacy test fixture via the explicit reconciliation endpoint.
        using var reconciled = await production.PutAsJsonAsync(
            $"/api/item-units/{unlocated.ItemUnitId}/location", new UnitLocationRequest(Main), Cancel);
        Assert.Equal(Main, (await reconciled.ReadAsync<ItemUnitDetails>()).LocationId);
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Two_orders_cannot_dispatch_the_same_serial_even_when_the_location_has_enough_stock()
    {
        using var admin = api.LoginAs(ErpRoles.Admin);
        using var production = api.LoginAs(ErpRoles.Production);
        using var sales = api.LoginAs(ErpRoles.Sales);
        var order = await StartAsync(admin, production);
        await ReceiveAsync(production, order, Main, "SAL-A", "SAL-B");
        var docs = new[] { await PrepareAsync(sales, order.ItemId), await PrepareAsync(sales, order.ItemId) };
        var responses = await Http.ParallelAsync(2, n => CompleteAsync(sales, docs[n - 1], ["SAL-A"]));
        var win = Assert.Single(responses, response => response.IsSuccessStatusCode);
        var shipment = await win.ReadAsync<ShipmentDocumentView>();
        var lose = Assert.Single(responses, response => !response.IsSuccessStatusCode);
        await lose.AssertProblemAsync(HttpStatusCode.Conflict, "item_unit_not_in_stock");
        Assert.Equal(1L, await CountIssuesAsync(order.ItemId));
        Assert.Equal(1m, await api.StockAsync(Main, order.ItemId));
        var losingDoc = docs.Single(doc => doc.DocumentId != shipment.DocumentId);
        Assert.True(await api.QueryAsync<bool>("SELECT shipment_id IS NULL FROM sales.shipment_document WHERE document_id = $1", losingDoc.DocumentId));
        Assert.Equal(0m, await api.QueryAsync<decimal>("SELECT shipped_quantity FROM sales.sales_order_line WHERE order_line_id = $1", losingDoc.OrderLineId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public void Omitted_serials_preserve_the_legacy_completion_command_json()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var date = new DateOnly(2026, 12, 22);
        var old = new { OrderId = 7, DocumentId = 3, Input = new { Quantity = 2m, ShippedOn = date } };
        var ordinary = new CompleteShipment(7, 3, new CompleteShipmentInput(2m, date));
        var serialized = new CompleteShipment(7, 3, new CompleteShipmentInput(2m, date, ["SAL-A", "SAL-B"]));
        Assert.Equal(JsonSerializer.Serialize(old, options), JsonSerializer.Serialize(ordinary, options));
        Assert.Contains("\"serialNumbers\":[\"SAL-A\",\"SAL-B\"]", JsonSerializer.Serialize(serialized, options));
    }

    [Fact]
    public async Task A_serial_transfer_and_sales_dispatch_cannot_both_post_the_same_unit()
    {
        using var admin = api.LoginAs(ErpRoles.Admin);
        using var production = api.LoginAs(ErpRoles.Production);
        using var sales = api.LoginAs(ErpRoles.Sales);
        var order = await StartAsync(admin, production);
        var other = await (await admin.PostAsJsonAsync("/api/stock-locations",
            new LocationRequest("S16-" + Guid.NewGuid().ToString("N")[..10], "Race destination", "STORE"), Cancel)).ReadAsync<LocationDetails>();
        await ReceiveAsync(production, order, Main, "SAL-RACE", "SAL-SPARE");
        var doc = await PrepareAsync(sales, order.ItemId);
        var responses = await Http.ParallelAsync(2, n => n == 1
            ? CompleteAsync(sales, doc, ["SAL-RACE"])
            : production.PostWithKeyAsync("/api/stock/transfers",
                new TransferRequest(order.ItemId, Main, other.LocationId, 1, null, null, ["SAL-RACE"])));
        Assert.Single(responses, r => r.IsSuccessStatusCode);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(1m, await api.StockAsync(Main, order.ItemId));
        var unit = Assert.Single(await UnitsAsync(sales, $"itemId={order.ItemId}"), u => u.SerialNumber == "SAL-RACE");
        var transferred = await api.StockAsync(other.LocationId, order.ItemId);
        if (unit.ShipmentId is { } shipmentId)
        {
            Assert.Equal("SHIPPED", unit.Status);
            Assert.Equal(0m, transferred);
            Assert.Equal(1L, await CountIssuesAsync(order.ItemId));
            Assert.Equal(shipmentId, await api.QueryAsync<int>("SELECT shipment_id FROM sales.shipment_document WHERE document_id = $1", doc.DocumentId));
        }
        else
        {
            Assert.Equal("IN_STOCK", unit.Status);
            Assert.Equal(other.LocationId, unit.LocationId);
            Assert.Equal(1m, transferred);
            Assert.Equal(0L, await CountIssuesAsync(order.ItemId));
            Assert.True(await api.QueryAsync<bool>("SELECT shipment_id IS NULL FROM sales.shipment_document WHERE document_id = $1", doc.DocumentId));
        }
        await api.AssertConsistentAsync();
    }

    private async Task AssertPendingAsync(ShipmentDocumentView doc, int itemId, decimal stock)
    {
        Assert.Equal(stock, await api.StockAsync(Main, itemId));
        Assert.Equal(0L, await CountIssuesAsync(itemId));
        Assert.True(await api.QueryAsync<bool>("SELECT shipment_id IS NULL FROM sales.shipment_document WHERE document_id = $1", doc.DocumentId));
        Assert.Equal(0m, await api.QueryAsync<decimal>("SELECT shipped_quantity FROM sales.sales_order_line WHERE order_line_id = $1", doc.OrderLineId));
    }

    private Task<long> CountIssuesAsync(int itemId) =>
        api.QueryAsync<long>("SELECT count(*) FROM inventory.stock_movement WHERE item_id = $1 AND movement_type = 'SALE_ISSUE'", itemId);

    private static async Task<IReadOnlyList<ItemUnitDetails>> UnitsAsync(HttpClient client, string query) =>
        (await client.GetFromJsonAsync<Paged<ItemUnitDetails>>($"/api/item-units?{query}", Cancel))!.Items;

    private async Task<ProductionOrderDetails> StartAsync(HttpClient admin, HttpClient production)
    {
        var day = Today;
        var factory = await api.ApprovedPlanAsync(admin, production, serializedTables: true, bomFrom: day.AddDays(-5));
        var table = factory.Table;
        await (await admin.PutAsJsonAsync($"/api/items/{table.ItemId}", new ItemRequest(
            table.ItemCode, table.ItemName, table.Description, table.CategoryCode, table.UnitCode,
            false, true, false, true, true, table.StandardCost, 100m, table.ReorderLevel, table.LeadTimeDays), Cancel))
            .ReadAsync<ItemDetails>();
        await production.CountAsync(Main, factory.Screws.ItemId, 10, day.AddDays(-4));
        await production.CountAsync(Main, factory.Wood.ItemId, 2, day.AddDays(-4));
        var order = await (await production.CreateOrderAsync(factory.LineId, 4)).ReadAsync<ProductionOrderDetails>();
        await (await production.OrderActionAsync(order.ProductionOrderId, "release")).ReadAsync<ProductionOrderDetails>();
        await (await production.OrderActionAsync(order.ProductionOrderId, "start", day.AddDays(-3))).ReadAsync<ProductionOrderDetails>();
        await production.IssueAsync(order.ProductionOrderId, factory.Screws.ItemId, 2, day.AddDays(-3));
        await production.IssueAsync(order.ProductionOrderId, factory.Wood.ItemId, 0.44m, day.AddDays(-3));
        return order;
    }

    private static async Task<ReceiptPosted> ReceiveAsync(HttpClient production, ProductionOrderDetails order, int location, params string[] serials) =>
        await (await production.PostWithKeyAsync($"/api/production-orders/{order.ProductionOrderId}/receipts",
            new ReceiptRequest(location, serials.Length, Today.AddDays(-2), serials, null))).ReadAsync<ReceiptPosted>();

    private async Task<ShipmentDocumentView> PrepareAsync(HttpClient sales, int itemId, decimal quantity = 1m)
    {
        var customer = await api.QueryAsync<int>("SELECT customer_id FROM core.customer WHERE is_active ORDER BY customer_id LIMIT 1");
        var order = await (await sales.PostWithKeyAsync("/api/sales-orders",
            new NewOrder("S16-" + Guid.NewGuid().ToString("N")[..16], customer, Today, "TRY"))).ReadAsync<OrderHeader>();
        var line = await (await sales.PostWithKeyAsync($"/api/sales-orders/{order.OrderId}/lines",
            new OrderLineInput(itemId, quantity, 100m, 20m))).ReadAsync<OrderLineView>();
        (await sales.PostWithKeyAsync($"/api/sales-orders/{order.OrderId}/confirmation", new { })).EnsureSuccessStatusCode();
        return await ShipmentApi.PrepareAsync(sales, order.OrderId, line.OrderLineId, Main, quantity);
    }

    private static Task<HttpResponseMessage> CompleteAsync(HttpClient sales, ShipmentDocumentView document, string[]? serials, Guid? key = null, decimal quantity = 1m, DateOnly? postedOn = null) =>
        sales.PostWithKeyAsync($"{ShipmentApi.Documents(document.OrderId)}/{document.DocumentId}/completion",
            new CompleteShipmentInput(quantity, postedOn ?? Today, serials), key);
}
