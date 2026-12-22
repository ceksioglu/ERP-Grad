using System.Net;
using System.Net.Http.Json;
using Erp.Core.Features.Items;
using Erp.IntegrationTests.Infrastructure;
using Erp.IntegrationTests.Manufacturing.TestApi;
using Erp.Inventory.Features.Locations;
using Erp.Inventory.Features.Transfers;
using Erp.Manufacturing.Features.Orders;
using Erp.Shared.Queries;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Manufacturing;

/// <summary>
/// INV-9: every unit of a serial-numbered item in stock has a location, and moves only with the stock it's part of:
/// received from production, transferred, shipped, and back again when one of those is reversed.
/// </summary>
[Trait("Rule", "INV-9")]
public sealed class ItemUnitTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const int Main = 1; // DEPO-ANA
    private const string MainCode = "DEPO-ANA";
    private const int Pieces = 2; // HM-0002, without serial numbers
    private static readonly DateOnly Started = new(2026, 12, 1);
    private static readonly DateOnly Received = new(2026, 12, 5);
    private static readonly DateOnly OpeningCount = new(2026, 10, 1);

    private readonly HttpClient production = api.LoginAs(ErpRoles.Production);
    private readonly HttpClient admin = api.LoginAs(ErpRoles.Admin);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    [Fact]
    public async Task A_received_unit_knows_its_receipt_and_location()
    {
        var order = await StartedOrderAsync();

        var receipt = await (await ReceiveAsync(order, Received, "S-1", "S-2")).ReadAsync<ReceiptPosted>();

        var units = await UnitsAsync($"itemId={order.ItemId}&locationId={Main}");
        Assert.Equal(["S-1", "S-2"], units.Select(unit => unit.SerialNumber));
        Assert.All(units, unit => Assert.Equal(
            ((int?)receipt.ProductionReceiptId, (int?)Main, MainCode, (DateOnly?)Received),
            (unit.ProductionReceiptId, unit.LocationId, unit.LocationCode, unit.LocatedSince)));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task A_transfer_moves_the_units_it_names()
    {
        var order = await StockedAsync("S-1", "S-2", "S-3");
        var store = await NewLocationAsync();

        var transfer = await (await TransferAsync(order.ItemId, Main, store.LocationId, 2, new DateOnly(2026, 12, 8), "S-1", " S-3 ")).ReadAsync<TransferDetails>();

        Assert.Equal([("S-1", store.LocationCode), ("S-2", MainCode), ("S-3", store.LocationCode)], await WhereAsync(order));
        var moved = await UnitsAsync($"transferId={transfer.TransferId}");
        Assert.Equal(["S-1", "S-3"], moved.Select(unit => unit.SerialNumber));
        Assert.All(moved, unit => Assert.Equal(new DateOnly(2026, 12, 8), unit.LocatedSince));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task A_transfer_names_one_unit_at_its_source_for_each_that_moves()
    {
        var order = await StockedAsync("S-1", "S-2");
        var store = await NewLocationAsync();
        await (await TransferAsync(order.ItemId, Main, store.LocationId, 1, null, "S-2")).ReadAsync<TransferDetails>();

        var none = await TransferAsync(order.ItemId, Main, store.LocationId, 1, null);
        var tooMany = await TransferAsync(order.ItemId, Main, store.LocationId, 1, null, "S-1", "S-2");
        var elsewhere = await TransferAsync(order.ItemId, Main, store.LocationId, 1, null, "S-2");
        var unknown = await TransferAsync(order.ItemId, Main, store.LocationId, 1, null, "S-9");

        await none.AssertProblemAsync(HttpStatusCode.BadRequest, "serial_numbers_mismatch");
        await tooMany.AssertProblemAsync(HttpStatusCode.BadRequest, "serial_numbers_mismatch");
        await elsewhere.AssertProblemAsync(HttpStatusCode.Conflict, "item_unit_elsewhere");
        await unknown.AssertProblemAsync(HttpStatusCode.Conflict, "item_unit_not_in_stock");
        Assert.Equal([("S-1", MainCode), ("S-2", store.LocationCode)], await WhereAsync(order));
        Assert.Equal(1m, await api.StockAsync(Main, order.ItemId)); // the refused transfers moved nothing
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Items_without_serial_numbers_are_transferred_without_them()
    {
        var (from, to) = (await NewLocationAsync(), await NewLocationAsync());
        await production.CountAsync(from.LocationId, Pieces, 5);

        var named = await TransferAsync(Pieces, from.LocationId, to.LocationId, 1, null, "S-1");
        var plain = await TransferAsync(Pieces, from.LocationId, to.LocationId, 2, null);

        await named.AssertProblemAsync(HttpStatusCode.BadRequest, "serial_numbers_not_allowed");
        Assert.Equal(HttpStatusCode.Created, plain.StatusCode);
        Assert.Equal((3m, 2m), (await api.StockAsync(from.LocationId, Pieces), await api.StockAsync(to.LocationId, Pieces)));
    }

    [Fact]
    public async Task A_unit_does_not_leave_before_the_day_it_came()
    {
        var order = await StockedAsync("S-1");
        await (await ReceiveAsync(order, new DateOnly(2026, 12, 10), "S-2")).ReadAsync<ReceiptPosted>();
        var store = await NewLocationAsync();

        // One unit was in stock on 7 December, so the quantity alone would pass; but that was S-1.
        var early = await TransferAsync(order.ItemId, Main, store.LocationId, 1, new DateOnly(2026, 12, 7), "S-2");
        var right = await TransferAsync(order.ItemId, Main, store.LocationId, 1, new DateOnly(2026, 12, 7), "S-1");

        await early.AssertProblemAsync(HttpStatusCode.Conflict, "item_unit_not_there_yet");
        Assert.Equal(HttpStatusCode.Created, right.StatusCode);
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Reversing_a_transfer_moves_the_same_units_back()
    {
        var order = await StockedAsync("S-1", "S-2");
        var store = await NewLocationAsync();
        var transfer = await (await TransferAsync(order.ItemId, Main, store.LocationId, 1, null, "S-2")).ReadAsync<TransferDetails>();

        var reversed = await (await ReverseTransferAsync(transfer.TransferId)).ReadAsync<TransferDetails>();

        Assert.True(reversed.Reversed);
        Assert.Equal([("S-1", MainCode), ("S-2", MainCode)], await WhereAsync(order));
        Assert.Equal(Today, (await UnitsAsync($"transferId={transfer.TransferId}")).Single().LocatedSince);
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task A_transfer_is_not_reversed_once_its_unit_has_moved_on()
    {
        var order = await StockedAsync("S-1", "S-2");
        var (store, other) = (await NewLocationAsync(), await NewLocationAsync());
        var first = await (await TransferAsync(order.ItemId, Main, store.LocationId, 1, null, "S-1")).ReadAsync<TransferDetails>();
        await (await TransferAsync(order.ItemId, Main, store.LocationId, 1, null, "S-2")).ReadAsync<TransferDetails>();
        await (await TransferAsync(order.ItemId, store.LocationId, other.LocationId, 1, null, "S-1")).ReadAsync<TransferDetails>();

        // The store still has one in stock, so the quantity alone would pass; but that's S-2.
        var response = await ReverseTransferAsync(first.TransferId);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "item_unit_elsewhere");
        Assert.Equal([("S-1", other.LocationCode), ("S-2", store.LocationCode)], await WhereAsync(order));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task A_transfer_whose_units_were_not_recorded_is_not_reversed()
    {
        var order = await StockedAsync("S-1");
        var store = await NewLocationAsync();
        var transfer = await (await TransferAsync(order.ItemId, Main, store.LocationId, 1, null, "S-1")).ReadAsync<TransferDetails>();
        // A transfer from before units had locations has no list of units. These rows are final, so the trigger is off for a moment.
        await api.ExecuteAsync("ALTER TABLE production.item_unit_transfer DISABLE TRIGGER keep_item_unit_transfer");
        await api.ExecuteAsync("DELETE FROM production.item_unit_transfer WHERE transfer_id = $1", transfer.TransferId);
        await api.ExecuteAsync("ALTER TABLE production.item_unit_transfer ENABLE TRIGGER keep_item_unit_transfer");

        var response = await ReverseTransferAsync(transfer.TransferId);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "serial_numbers_not_recorded");
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task A_shipment_takes_units_from_its_location_and_its_reversal_puts_them_back()
    {
        var order = await StockedAsync("S-1", "S-2");
        var store = await NewLocationAsync();
        await (await TransferAsync(order.ItemId, Main, store.LocationId, 1, null, "S-1")).ReadAsync<TransferDetails>();
        var sale = await api.NewSalesOrderLineAsync(order.ItemId, 2);

        var elsewhere = await ShipAsync(sale, order.ItemId, Main, "S-1"); // Main has S-2
        var shipment = await (await ShipAsync(sale, order.ItemId, store.LocationId, "S-1")).ReadAsync<int>();
        var sent = (await UnitsAsync($"shipmentId={shipment}")).Single();
        var gone = await TransferAsync(order.ItemId, Main, store.LocationId, 1, null, "S-1");
        await (await production.PostAsync($"/test/manufacturing/shipments/{shipment}/reverse", null, Cancel)).ReadAsync<int>();
        var back = await UnitsAsync($"itemId={order.ItemId}&locationId={store.LocationId}");
        var again = await ShipAsync(sale, order.ItemId, store.LocationId, "S-1");

        await elsewhere.AssertProblemAsync(HttpStatusCode.Conflict, "item_unit_elsewhere");
        Assert.Equal(("S-1", "SHIPPED", null, null), (sent.SerialNumber, sent.Status, sent.LocationId, sent.LocatedSince));
        await gone.AssertProblemAsync(HttpStatusCode.Conflict, "item_unit_not_in_stock");
        Assert.Equal(("S-1", "IN_STOCK", null, (DateOnly?)Today), (back.Single().SerialNumber, back.Single().Status, back.Single().ShipmentId, back.Single().LocatedSince));
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Shipping_without_naming_the_units_fails_and_saves_nothing()
    {
        var order = await StockedAsync("S-1");
        var sale = await api.NewSalesOrderLineAsync(order.ItemId, 1);

        var response = await production.PostAsJsonAsync("/test/manufacturing/shipments", new ShipUnits(sale, order.ItemId, Main, ["S-1"], ForgetUnits: true), Cancel);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(1m, await api.StockAsync(Main, order.ItemId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Shipping_without_naming_the_units_fails_even_when_a_unit_has_no_location()
    {
        var order = await StockedAsync("S-1", "S-2");
        await ForgetLocationAsync(order, "S-1");
        var unit = (await UnitsAsync($"itemId={order.ItemId}&withoutLocation=true")).Single();
        var sale = await api.NewSalesOrderLineAsync(order.ItemId, 1);

        // One of the two would leave, and only S-2 is known to be here, so the totals alone would pass.
        var response = await production.PostAsJsonAsync("/test/manufacturing/shipments", new ShipUnits(sale, order.ItemId, Main, ["S-2"], ForgetUnits: true), Cancel);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(2m, await api.StockAsync(Main, order.ItemId));
        Assert.Equal(HttpStatusCode.Created, (await ShipAsync(sale, order.ItemId, Main, "S-2")).StatusCode); // named, it ships
        await (await RecordAsync(unit.ItemUnitId, Main)).ReadAsync<ItemUnitDetails>();
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Reversing_a_shipment_without_its_units_fails_and_saves_nothing()
    {
        var order = await StockedAsync("S-1");
        var sale = await api.NewSalesOrderLineAsync(order.ItemId, 1);
        var shipment = await (await ShipAsync(sale, order.ItemId, Main, "S-1")).ReadAsync<int>();

        var forgotten = await production.PostAsync($"/test/manufacturing/shipments/{shipment}/reverse?forgetUnits=true", null, Cancel);

        Assert.Equal(HttpStatusCode.InternalServerError, forgotten.StatusCode);
        Assert.Equal(0m, await api.StockAsync(Main, order.ItemId));
        Assert.Equal("SHIPPED", (await UnitsAsync($"shipmentId={shipment}")).Single().Status);
        await (await production.PostAsync($"/test/manufacturing/shipments/{shipment}/reverse", null, Cancel)).ReadAsync<int>();
        Assert.Equal([("S-1", MainCode)], await WhereAsync(order));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task A_customer_return_puts_the_units_it_names_at_its_location()
    {
        var order = await StockedAsync("S-1", "S-2");
        var store = await NewLocationAsync();
        var sale = await api.NewSalesOrderLineAsync(order.ItemId, 2);
        var other = await api.NewSalesOrderLineAsync(order.ItemId, 2);
        var shipment = await (await ShipAsync(sale, order.ItemId, Main, "S-1")).ReadAsync<int>();
        await (await ShipAsync(other, order.ItemId, Main, "S-2")).ReadAsync<int>();

        var early = await ReturnAsync(sale, order.ItemId, store.LocationId, Today.AddDays(-1), "S-1");
        var wrongLine = await ReturnAsync(other, order.ItemId, store.LocationId, Today, "S-1");
        var back = await (await ReturnAsync(sale, order.ItemId, store.LocationId, Today, "S-1")).ReadAsync<int>();
        await (await ShipAsync(sale, order.ItemId, store.LocationId, "S-1")).ReadAsync<int>(); // sent again, and back again
        await (await ReturnAsync(sale, order.ItemId, store.LocationId, Today, "S-1")).ReadAsync<int>();

        await early.AssertProblemAsync(HttpStatusCode.Conflict, "item_unit_shipped_later");
        await wrongLine.AssertProblemAsync(HttpStatusCode.Conflict, "item_unit_not_with_customer");
        var unit = (await UnitsAsync($"returnId={back}")).Single();
        Assert.Equal(("S-1", "IN_STOCK", (int?)store.LocationId, null, (DateOnly?)Today),
            (unit.SerialNumber, unit.Status, unit.LocationId, unit.ShipmentId, unit.LocatedSince));
        Assert.Empty(await UnitsAsync($"orderLineId={sale}"));
        Assert.Equal(["S-2"], (await UnitsAsync($"orderLineId={other}")).Select(row => row.SerialNumber)); // still with the customer
        Assert.Equal(shipment, await api.QueryAsync<int>("SELECT shipment_id FROM production.item_unit_return WHERE return_id = $1", back));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Taking_units_back_without_naming_them_fails_and_saves_nothing()
    {
        var order = await StockedAsync("S-1");
        var sale = await api.NewSalesOrderLineAsync(order.ItemId, 1);
        var shipment = await (await ShipAsync(sale, order.ItemId, Main, "S-1")).ReadAsync<int>();

        var forgotten = await production.PostAsJsonAsync("/test/manufacturing/returns", new ReturnUnits(sale, order.ItemId, Main, Today, ["S-1"], ForgetUnits: true), Cancel);

        Assert.Equal(HttpStatusCode.InternalServerError, forgotten.StatusCode);
        Assert.Equal(0m, await api.StockAsync(Main, order.ItemId));
        Assert.Equal("SHIPPED", (await UnitsAsync($"shipmentId={shipment}")).Single().Status);
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Only_one_of_two_people_gets_a_unit()
    {
        var order = await StockedAsync("S-1", "S-2", "S-3");
        var store = await NewLocationAsync();
        var sale = await api.NewSalesOrderLineAsync(order.ItemId, 3);

        // There's enough stock for both. They take turns on its balance, and the second finds the unit gone.
        var responses = await Task.WhenAll(
            TransferAsync(order.ItemId, Main, store.LocationId, 1, null, "S-2"),
            ShipAsync(sale, order.ItemId, Main, "S-2"));

        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task A_unit_without_a_location_waits_until_somebody_records_it()
    {
        var order = await StockedAsync("S-1", "S-2");
        await ForgetLocationAsync(order, "S-1");
        var store = await NewLocationAsync();
        var sale = await api.NewSalesOrderLineAsync(order.ItemId, 1);
        var unit = (await UnitsAsync($"itemId={order.ItemId}&withoutLocation=true")).Single();

        var transfer = await TransferAsync(order.ItemId, Main, store.LocationId, 1, null, "S-1");
        var shipment = await ShipAsync(sale, order.ItemId, Main, "S-1");
        var noStock = await RecordAsync(unit.ItemUnitId, store.LocationId);
        var nowhere = await RecordAsync(unit.ItemUnitId, 999_999);
        var recorded = await (await RecordAsync(unit.ItemUnitId, Main)).ReadAsync<ItemUnitDetails>();
        var retry = await (await RecordAsync(unit.ItemUnitId, Main)).ReadAsync<ItemUnitDetails>();
        var moved = await RecordAsync(unit.ItemUnitId, store.LocationId);
        var shipped = await ShipAsync(sale, order.ItemId, Main, "S-1");

        Assert.Equal("S-1", unit.SerialNumber);
        await transfer.AssertProblemAsync(HttpStatusCode.Conflict, "item_unit_location_unknown");
        await shipment.AssertProblemAsync(HttpStatusCode.Conflict, "item_unit_location_unknown");
        await noStock.AssertProblemAsync(HttpStatusCode.Conflict, "item_unit_over_stock");
        await nowhere.AssertProblemAsync(HttpStatusCode.BadRequest, "unknown_location");
        Assert.Equal((MainCode, (DateOnly?)Today), (recorded.LocationCode, recorded.LocatedSince));
        Assert.Equal(recorded, retry);
        await moved.AssertProblemAsync(HttpStatusCode.Conflict, "item_unit_location_known");
        Assert.Equal(HttpStatusCode.Created, shipped.StatusCode);
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Two_people_do_not_record_a_unit_at_two_locations()
    {
        var order = await StockedAsync("S-1", "S-2");
        var store = await NewLocationAsync();
        await (await TransferAsync(order.ItemId, Main, store.LocationId, 1, null, "S-2")).ReadAsync<TransferDetails>();
        await ForgetLocationAsync(order, "S-1");
        await ForgetLocationAsync(order, "S-2");
        var units = await UnitsAsync($"itemId={order.ItemId}&withoutLocation=true");

        // Each location has stock for one unit, and they're different balances, so only the unit's own lock is left.
        var responses = await Task.WhenAll(RecordAsync(units[0].ItemUnitId, Main), RecordAsync(units[0].ItemUnitId, store.LocationId));

        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
        await responses.Single(response => response.StatusCode != HttpStatusCode.OK).AssertProblemAsync(HttpStatusCode.Conflict, "item_unit_location_known");
        var first = (await UnitsAsync($"itemId={order.ItemId}")).Single(unit => unit.LocationId is not null);
        await (await RecordAsync(units[1].ItemUnitId, first.LocationId == Main ? store.LocationId : Main)).ReadAsync<ItemUnitDetails>();
        await api.AssertConsistentAsync();
    }

    [Theory]
    [InlineData(ErpRoles.Purchasing, true)]
    [InlineData(ErpRoles.Sales, false)]
    [InlineData(ErpRoles.HR, false)]
    public async Task Whoever_moves_stock_records_locations(string role, bool allowed)
    {
        var order = await StockedAsync("S-1");
        await ForgetLocationAsync(order, "S-1");
        var unit = (await UnitsAsync($"itemId={order.ItemId}")).Single();

        var response = await api.LoginAs(role).PutAsJsonAsync($"/api/item-units/{unit.ItemUnitId}/location", new UnitLocationRequest(Main), Cancel);

        if (allowed)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        else
        {
            await response.AssertProblemAsync(HttpStatusCode.Forbidden, "forbidden");
            await (await RecordAsync(unit.ItemUnitId, Main)).ReadAsync<ItemUnitDetails>(); // so the next test's consistency check holds
        }
        await (await admin.GetAsync("/api/item-units/999999", Cancel)).AssertProblemAsync(HttpStatusCode.NotFound, "item_unit_not_found");
    }

    [Fact]
    public async Task A_serial_numbered_item_is_not_a_material()
    {
        var factory = await api.ApprovedPlanAsync(admin, production);
        await production.CountAsync(Main, factory.Screws.ItemId, 10, OpeningCount);
        var order = await (await production.CreateOrderAsync(factory.LineId, 4)).ReadAsync<ProductionOrderDetails>();
        await (await production.OrderActionAsync(order.ProductionOrderId, "release")).ReadAsync<ProductionOrderDetails>();
        await (await production.OrderActionAsync(order.ProductionOrderId, "start", Started)).ReadAsync<ProductionOrderDetails>();
        // As if the screws had serial numbers all along: the API can't switch that on once they're used (CORE-11).
        await api.ExecuteAsync("UPDATE core.item SET is_serialized = TRUE, is_purchasable = FALSE WHERE item_id = $1", factory.Screws.ItemId);
        try
        {
            var issue = await production.PostWithKeyAsync($"/api/production-orders/{order.ProductionOrderId}/material-issues", new MaterialRequest(factory.Screws.ItemId, Main, 1, Started));
            var bom = await (await production.PostWithKeyAsync($"/api/boms/{factory.BomId}/revisions", new { })).ReadAsync<BomId>();
            var line = await production.PostWithKeyAsync($"/api/boms/{bom.BomIdValue}/lines", new { componentItemId = factory.Screws.ItemId, quantityPer = 1m, scrapPercent = 0m });

            await issue.AssertProblemAsync(HttpStatusCode.Conflict, "component_has_serial_numbers");
            await line.AssertProblemAsync(HttpStatusCode.Conflict, "component_has_serial_numbers");
        }
        finally
        {
            await api.ExecuteAsync("UPDATE core.item SET is_serialized = FALSE WHERE item_id = $1", factory.Screws.ItemId);
        }
    }

    private sealed record BomId([property: System.Text.Json.Serialization.JsonPropertyName("bomId")] int BomIdValue);

    /// <summary>A started order for 4 serial-numbered tables of a new item, with all its material issued.</summary>
    private async Task<ProductionOrderDetails> StartedOrderAsync()
    {
        var factory = await api.ApprovedPlanAsync(admin, production, serializedTables: true);
        await production.CountAsync(Main, factory.Screws.ItemId, 10, OpeningCount);
        await production.CountAsync(Main, factory.Wood.ItemId, 2, OpeningCount);
        var order = await (await production.CreateOrderAsync(factory.LineId, 4)).ReadAsync<ProductionOrderDetails>();
        await (await production.OrderActionAsync(order.ProductionOrderId, "release")).ReadAsync<ProductionOrderDetails>();
        await (await production.OrderActionAsync(order.ProductionOrderId, "start", Started)).ReadAsync<ProductionOrderDetails>();
        await production.IssueAsync(order.ProductionOrderId, factory.Screws.ItemId, 2, Started);
        await production.IssueAsync(order.ProductionOrderId, factory.Wood.ItemId, 0.44m, Started);
        return order;
    }

    /// <summary>A started order whose tables with these serial numbers came into the main warehouse on 5 December.</summary>
    private async Task<ProductionOrderDetails> StockedAsync(params string[] serials)
    {
        var order = await StartedOrderAsync();
        await (await ReceiveAsync(order, Received, serials)).ReadAsync<ReceiptPosted>();
        return order;
    }

    /// <summary>Makes a unit look like one from before locations were recorded.</summary>
    private Task ForgetLocationAsync(ProductionOrderDetails order, string serial) => api.ExecuteAsync(
        "UPDATE production.item_unit SET location_id = NULL, located_since = NULL, production_receipt_id = NULL WHERE item_id = $1 AND serial_number = $2", order.ItemId, serial);

    private async Task<LocationDetails> NewLocationAsync() =>
        await (await admin.PostAsJsonAsync("/api/stock-locations", new LocationRequest($"T-{Random.Shared.Next(100_000_000):D8}", "Test shelf", "STORE"), Cancel))
            .ReadAsync<LocationDetails>();

    private Task<HttpResponseMessage> ReceiveAsync(ProductionOrderDetails order, DateOnly on, params string[] serials) =>
        production.PostWithKeyAsync($"/api/production-orders/{order.ProductionOrderId}/receipts", new ReceiptRequest(Main, serials.Length, on, serials, null));

    private Task<HttpResponseMessage> TransferAsync(int itemId, int from, int to, decimal quantity, DateOnly? on, params string[] serials) =>
        production.PostWithKeyAsync("/api/stock/transfers", new TransferRequest(itemId, from, to, quantity, on, null, serials));

    private Task<HttpResponseMessage> ReverseTransferAsync(int transferId) =>
        production.PostWithKeyAsync($"/api/stock/transfers/{transferId}/reverse", new { reason = "Wrong store" });

    private Task<HttpResponseMessage> ShipAsync(int orderLineId, int itemId, int locationId, params string[] serials) =>
        production.PostAsJsonAsync("/test/manufacturing/shipments", new ShipUnits(orderLineId, itemId, locationId, serials), Cancel);

    private Task<HttpResponseMessage> ReturnAsync(int orderLineId, int itemId, int locationId, DateOnly on, params string[] serials) =>
        production.PostAsJsonAsync("/test/manufacturing/returns", new ReturnUnits(orderLineId, itemId, locationId, on, serials), Cancel);

    private Task<HttpResponseMessage> RecordAsync(int itemUnitId, int locationId) =>
        production.PutAsJsonAsync($"/api/item-units/{itemUnitId}/location", new UnitLocationRequest(locationId), Cancel);

    private async Task<IReadOnlyList<ItemUnitDetails>> UnitsAsync(string query) =>
        (await production.GetFromJsonAsync<Paged<ItemUnitDetails>>($"/api/item-units?{query}", Cancel))!.Items;

    private async Task<(string Serial, string? Location)[]> WhereAsync(ProductionOrderDetails order) =>
        [.. (await UnitsAsync($"productionOrderId={order.ProductionOrderId}")).Select(unit => (unit.SerialNumber, unit.LocationCode))];
}
