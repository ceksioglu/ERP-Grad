using System.Net;
using System.Net.Http.Json;
using Erp.IntegrationTests.Infrastructure;
using Erp.IntegrationTests.Manufacturing.TestApi;
using Erp.Manufacturing.Features.Orders;
using Erp.Shared.Queries;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Manufacturing;

/// <summary>
/// Finished goods received from production orders (MFG-16 to MFG-19), completing an order, and shipping serialized
/// units through IItemUnits (SAL-16).
/// </summary>
public sealed class ReceiptTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const int Main = 1; // DEPO-ANA
    private static readonly DateOnly Started = new(2026, 12, 1);
    private static readonly DateOnly OpeningCount = new(2026, 10, 1);

    private readonly HttpClient production = api.LoginAs(ErpRoles.Production);
    private readonly HttpClient admin = api.LoginAs(ErpRoles.Admin);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>
    /// An order for 4 tables of the shared factory, released and (unless asked not to) started on 1 December 2026, with
    /// all its material issued: 2 packs of screws and 0.44 m3 of wood, unless asked to issue less.
    /// </summary>
    private async Task<(ProductionData.Factory Factory, ProductionOrderDetails Order)> OrderAsync(
        bool start = true, decimal screws = 2, decimal wood = 0.44m, bool serialized = false, string unit = "PIECE")
    {
        var factory = await api.ApprovedPlanAsync(admin, production, serialized, unit);
        await production.CountAsync(Main, factory.Screws.ItemId, 10, OpeningCount);
        await production.CountAsync(Main, factory.Wood.ItemId, 2, OpeningCount);
        var order = await (await production.CreateOrderAsync(factory.LineId, 4)).ReadAsync<ProductionOrderDetails>();
        await (await production.OrderActionAsync(order.ProductionOrderId, "release")).ReadAsync<ProductionOrderDetails>();
        if (!start)
        {
            return (factory, order);
        }
        await (await production.OrderActionAsync(order.ProductionOrderId, "start", Started)).ReadAsync<ProductionOrderDetails>();
        foreach (var (item, quantity) in new[] { (factory.Screws.ItemId, screws), (factory.Wood.ItemId, wood) }.Where(issue => issue.Item2 > 0))
        {
            await (await production.PostWithKeyAsync($"/api/production-orders/{order.ProductionOrderId}/material-issues",
                new MaterialRequest(item, Main, quantity, Started))).ReadAsync<MaterialPosted>();
        }
        return (factory, order);
    }

    [Fact]
    [Trait("Rule", "MFG-13")]
    [Trait("Rule", "MFG-16")]
    public async Task Goods_go_into_stock_and_the_order_completes_short_with_late_receipts_still_allowed()
    {
        var (factory, order) = await OrderAsync();

        var response = await ReceiveAsync(order, 2, new DateOnly(2026, 12, 5));
        var received = await response.ReadAsync<ReceiptPosted>();
        var completed = await (await production.OrderActionAsync(order.ProductionOrderId, "complete", new DateOnly(2026, 12, 6))).ReadAsync<ProductionOrderDetails>();
        var late = await (await ReceiveAsync(order, 1, new DateOnly(2026, 12, 6))).ReadAsync<ReceiptPosted>(); // recorded late, made by the finish
        var afterFinish = await ReceiveAsync(order, 1, new DateOnly(2026, 12, 7));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal((2m, 4m), (received.ReceivedQuantity, received.PlannedQuantity));
        Assert.Equal(("COMPLETED", "Completed", (DateOnly?)new DateOnly(2026, 12, 6)), (completed.Status, completed.StatusLabel, completed.ActualFinishDate));
        Assert.Equal(3m, late.ReceivedQuantity);
        await afterFinish.AssertProblemAsync(HttpStatusCode.Conflict, "receipt_after_finish");
        Assert.Equal(3m, await api.StockAsync(Main, factory.Table.ItemId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-13")]
    public async Task An_order_does_not_finish_before_goods_came_from_it()
    {
        var (_, order) = await OrderAsync();
        await (await ReceiveAsync(order, 2, new DateOnly(2026, 12, 5))).ReadAsync<ReceiptPosted>();

        var tooEarly = await production.OrderActionAsync(order.ProductionOrderId, "complete", new DateOnly(2026, 12, 4));
        var sameDay = await production.OrderActionAsync(order.ProductionOrderId, "complete", new DateOnly(2026, 12, 5));

        await tooEarly.AssertProblemAsync(HttpStatusCode.Conflict, "finish_before_receipt");
        Assert.Equal((DateOnly?)new DateOnly(2026, 12, 5), (await sameDay.ReadAsync<ProductionOrderDetails>()).ActualFinishDate);
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task An_order_goods_came_from_is_not_cancelled()
    {
        var (_, order) = await OrderAsync();
        await (await ReceiveAsync(order, 1)).ReadAsync<ReceiptPosted>();

        var response = await production.OrderActionAsync(order.ProductionOrderId, "cancel");

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "order_has_receipts");
        await api.AssertConsistentAsync();
    }

    // MFG-16: goods are received only from in-progress or completed orders, and not before the actual start.

    [Fact]
    [Trait("Rule", "MFG-16")]
    public async Task Receipt_from_a_not_started_order()
    {
        var (factory, order) = await OrderAsync(start: false);

        var response = await ReceiveAsync(order, 1);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "order_not_started_for_receipt");
        Assert.Equal(0m, await api.StockAsync(Main, factory.Table.ItemId));
    }

    [Fact]
    [Trait("Rule", "MFG-16")]
    public async Task Receipt_before_order_start()
    {
        var (_, order) = await OrderAsync();

        var response = await ReceiveAsync(order, 1, Started.AddDays(-1));

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "receipt_before_start");
    }

    // MFG-17: received goods can't exceed the planned quantity.

    [Fact]
    [Trait("Rule", "MFG-17")]
    public async Task Receipt_above_planned_quantity()
    {
        var (factory, order) = await OrderAsync(); // 4 tables

        var tooMany = await ReceiveAsync(order, 5);
        await (await ReceiveAsync(order, 4)).ReadAsync<ReceiptPosted>();
        var oneMore = await ReceiveAsync(order, 1);

        await tooMany.AssertProblemAsync(HttpStatusCode.Conflict, "receipt_exceeds_planned");
        await oneMore.AssertProblemAsync(HttpStatusCode.Conflict, "receipt_exceeds_planned");
        Assert.Equal(4m, await api.StockAsync(Main, factory.Table.ItemId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-17")]
    public async Task Receipts_at_once_take_no_more_than_planned()
    {
        var (factory, order) = await OrderAsync();

        var responses = await Http.ParallelAsync(20, _ => ReceiveAsync(order, 1));

        Assert.Equal(4, responses.Count(response => response.StatusCode == HttpStatusCode.Created));
        foreach (var refused in responses.Where(response => response.StatusCode != HttpStatusCode.Created))
        {
            await refused.AssertProblemAsync(HttpStatusCode.Conflict, "receipt_exceeds_planned");
        }
        Assert.Equal(4m, await api.StockAsync(Main, factory.Table.ItemId));
        await api.AssertConsistentAsync();
    }

    // Quantities are stored with 3 decimals. A finer one is refused: the database would round it, and the answer wouldn't
    // match what was saved.

    [Fact]
    public async Task A_receipt_is_stored_exactly_as_answered()
    {
        var (factory, order) = await OrderAsync(unit: "KG"); // 4 kg of an item that allows fractions

        var tooFine = await ReceiveAsync(order, 1.0004m);
        var received = await (await ReceiveAsync(order, 1.234m)).ReadAsync<ReceiptPosted>();

        await tooFine.AssertProblemAsync(HttpStatusCode.BadRequest, "quantity_too_precise");
        Assert.Equal(1.234m, received.ReceivedQuantity); // the refused receipt added nothing
        Assert.Equal(1.234m, await api.QueryAsync<decimal>(
            "SELECT quantity FROM production.production_receipt WHERE production_receipt_id = $1", received.ProductionReceiptId));
        Assert.Equal(1.234m, await api.QueryAsync<decimal>(
            "SELECT received_quantity FROM production.production_order WHERE production_order_id = $1", order.ProductionOrderId));
        Assert.Equal(1.234m, await api.StockAsync(Main, factory.Table.ItemId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Plans_orders_and_material_take_no_finer_quantities_than_are_stored()
    {
        var (factory, order) = await OrderAsync(unit: "KG", wood: 0.2m);
        var plan = await production.NewPlanAsync();

        HttpResponseMessage[] refused =
        [
            await production.AddPlanLineAsync(plan.PlanId, factory.Table.ItemId, 1.0004m),
            await production.CreateOrderAsync(factory.LineId, 1.0004m),
            await IssueAsync(order, factory.Wood.ItemId, 0.1004m),
            await ReturnAsync(order, factory.Wood.ItemId, 0.1005m),
        ];

        foreach (var response in refused)
        {
            await response.AssertProblemAsync(HttpStatusCode.BadRequest, "quantity_too_precise");
        }
        Assert.Equal(0.2m, await api.QueryAsync<decimal>(
            "SELECT issued_quantity FROM production.production_order_component WHERE production_order_id = $1 AND component_item_id = $2",
            order.ProductionOrderId, factory.Wood.ItemId));
        Assert.Equal(1.8m, await api.StockAsync(Main, factory.Wood.ItemId));
        await api.AssertConsistentAsync();
    }

    // MFG-18: materials are issued before finished goods are received, in proportion.

    [Fact]
    [Trait("Rule", "MFG-18")]
    public async Task Goods_are_received_only_as_far_as_the_issued_material_goes()
    {
        var (factory, order) = await OrderAsync(screws: 1); // half the screws: enough for 2 of the 4 tables
        var (_, nothingIssued) = await OrderAsync(screws: 0, wood: 0);

        var three = await ReceiveAsync(order, 3);
        var two = await ReceiveAsync(order, 2);
        await (await production.PostWithKeyAsync($"/api/production-orders/{order.ProductionOrderId}/material-issues",
            new MaterialRequest(factory.Screws.ItemId, Main, 1, null))).ReadAsync<MaterialPosted>();
        var theRest = await ReceiveAsync(order, 2);
        var none = await ReceiveAsync(nothingIssued, 1);

        await three.AssertProblemAsync(HttpStatusCode.Conflict, "material_not_issued");
        Assert.Equal(HttpStatusCode.Created, two.StatusCode);
        Assert.Equal(4m, (await theRest.ReadAsync<ReceiptPosted>()).ReceivedQuantity);
        await none.AssertProblemAsync(HttpStatusCode.Conflict, "material_not_issued");
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-18")]
    public async Task A_receipt_uses_only_material_issued_by_its_day()
    {
        var (factory, order) = await OrderAsync(screws: 0); // the wood on 1 December, the screws only on 8 December
        await (await IssueAsync(order, factory.Screws.ItemId, 2, new DateOnly(2026, 12, 8))).ReadAsync<MaterialPosted>();

        var tooEarly = await ReceiveAsync(order, 1, new DateOnly(2026, 12, 5));
        var sameDay = await ReceiveAsync(order, 1, new DateOnly(2026, 12, 8));

        await tooEarly.AssertProblemAsync(HttpStatusCode.Conflict, "material_not_issued");
        Assert.Equal(1m, (await sameDay.ReadAsync<ReceiptPosted>()).ReceivedQuantity);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-18")]
    public async Task Material_the_received_goods_used_does_not_come_back()
    {
        var (factory, order) = await OrderAsync(); // 2 packs of screws for 4 tables: half a pack each
        await (await ReceiveAsync(order, 2, new DateOnly(2026, 12, 5))).ReadAsync<ReceiptPosted>();

        var used = await ReturnAsync(order, factory.Screws.ItemId, 1.5m);
        var spare = await (await ReturnAsync(order, factory.Screws.ItemId, 1)).ReadAsync<MaterialPosted>();
        var more = await ReceiveAsync(order, 1);
        var beforeTheReceipt = await ReturnAsync(order, factory.Wood.ItemId, 0.3m, new DateOnly(2026, 12, 3)); // 12-05 still needs it

        await used.AssertProblemAsync(HttpStatusCode.Conflict, "return_used_by_receipts");
        Assert.Equal(1m, spare.IssuedQuantity); // enough for the 2 tables received
        await more.AssertProblemAsync(HttpStatusCode.Conflict, "material_not_issued");
        await beforeTheReceipt.AssertProblemAsync(HttpStatusCode.Conflict, "return_used_by_receipts");
        Assert.Equal(9m, await api.StockAsync(Main, factory.Screws.ItemId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-18")]
    public async Task A_completed_order_that_made_fewer_gives_back_what_it_did_not_use()
    {
        var (factory, order) = await OrderAsync(); // material for 4 tables
        await (await ReceiveAsync(order, 2, new DateOnly(2026, 12, 5))).ReadAsync<ReceiptPosted>();
        await (await production.OrderActionAsync(order.ProductionOrderId, "complete", new DateOnly(2026, 12, 6))).ReadAsync<ProductionOrderDetails>();

        var screws = await (await ReturnAsync(order, factory.Screws.ItemId, 1)).ReadAsync<MaterialPosted>();
        var wood = await (await ReturnAsync(order, factory.Wood.ItemId, 0.22m)).ReadAsync<MaterialPosted>();
        var tooMuch = await ReturnAsync(order, factory.Wood.ItemId, 0.001m);
        var late = await ReceiveAsync(order, 1, new DateOnly(2026, 12, 6)); // dated by the finish; the returns today count against it

        Assert.Equal((1m, 0.22m), (screws.IssuedQuantity, wood.IssuedQuantity));
        await tooMuch.AssertProblemAsync(HttpStatusCode.Conflict, "return_used_by_receipts");
        await late.AssertProblemAsync(HttpStatusCode.Conflict, "material_not_issued"); // its material went back
        Assert.Equal((9m, 1.78m), (await api.StockAsync(Main, factory.Screws.ItemId), await api.StockAsync(Main, factory.Wood.ItemId)));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-16")]
    public async Task A_closed_plans_orders_take_no_more_receipts()
    {
        var (factory, order) = await OrderAsync();
        await (await ReceiveAsync(order, 2, new DateOnly(2026, 12, 5))).ReadAsync<ReceiptPosted>();
        await (await production.OrderActionAsync(order.ProductionOrderId, "complete", new DateOnly(2026, 12, 6))).ReadAsync<ProductionOrderDetails>();
        await (await production.PostWithKeyAsync($"/api/production-plans/{factory.PlanId}/close", new { })).ReadAsync<object>();

        var afterClose = await ReceiveAsync(order, 1, new DateOnly(2026, 12, 6)); // dated by the finish, but the plan gave back what wasn't made

        await afterClose.AssertProblemAsync(HttpStatusCode.Conflict, "plan_closed");
        Assert.Equal(2m, await api.StockAsync(Main, factory.Table.ItemId));
        // The order says its plan is closed, so the screen can hide Receive goods.
        var read = await production.GetFromJsonAsync<ProductionOrderDetails>($"/api/production-orders/{order.ProductionOrderId}", Cancel);
        Assert.Equal(("APPROVED", "CLOSED"), (order.PlanStatus, read!.PlanStatus));
        Assert.False(string.IsNullOrEmpty(read.PlanStatusLabel));
        await api.AssertConsistentAsync();
    }

    // MFG-10: a completed order takes up its plan line at what it received.

    [Fact]
    [Trait("Rule", "MFG-10")]
    public async Task Completing_short_gives_the_rest_back_to_the_plan_line()
    {
        var (factory, order) = await OrderAsync(); // 4 of the line's 10 tables
        await (await ReceiveAsync(order, 2, new DateOnly(2026, 12, 5))).ReadAsync<ReceiptPosted>();

        await (await production.OrderActionAsync(order.ProductionOrderId, "complete", new DateOnly(2026, 12, 6))).ReadAsync<ProductionOrderDetails>();
        var assigned = await AssignedAsync(factory.LineId);
        var rest = await production.CreateOrderAsync(factory.LineId, 8);
        var more = await production.CreateOrderAsync(factory.LineId, 1);

        Assert.Equal(2m, assigned);
        Assert.Equal(HttpStatusCode.Created, rest.StatusCode);
        await more.AssertProblemAsync(HttpStatusCode.Conflict, "order_exceeds_plan_line");
        Assert.Equal(10m, await AssignedAsync(factory.LineId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-10")]
    public async Task A_late_receipt_on_a_completed_order_takes_room_on_its_plan_line_again()
    {
        var (factory, order) = await OrderAsync();
        await (await ReceiveAsync(order, 2, new DateOnly(2026, 12, 5))).ReadAsync<ReceiptPosted>();
        await (await production.OrderActionAsync(order.ProductionOrderId, "complete", new DateOnly(2026, 12, 6))).ReadAsync<ProductionOrderDetails>();

        var late = await (await ReceiveAsync(order, 1, new DateOnly(2026, 12, 6))).ReadAsync<ReceiptPosted>();
        var assigned = await AssignedAsync(factory.LineId);
        await (await production.CreateOrderAsync(factory.LineId, 7)).ReadAsync<ProductionOrderDetails>(); // the rest of the line
        var noRoom = await ReceiveAsync(order, 1, new DateOnly(2026, 12, 6));

        Assert.Equal((3m, 3m), (late.ReceivedQuantity, assigned));
        await noRoom.AssertProblemAsync(HttpStatusCode.Conflict, "receipt_exceeds_plan_line");
        Assert.Equal(3m, await api.StockAsync(Main, factory.Table.ItemId));
        Assert.Equal(10m, await AssignedAsync(factory.LineId));
        await api.AssertConsistentAsync();
    }

    // MFG-19: there can't be more serial numbers than units received.

    [Fact]
    [Trait("Rule", "MFG-19")]
    public async Task More_serial_numbers_than_units_received()
    {
        var (_, order) = await OrderAsync(serialized: true);

        var tooMany = await ReceiveAsync(order, 2, serials: ["S-1", "S-2", "S-3"]);
        var tooFew = await ReceiveAsync(order, 2, serials: ["S-1"]);
        var twice = await ReceiveAsync(order, 2, serials: ["S-1", "S-1"]);
        var missing = await ReceiveAsync(order, 2, serials: ["S-1", null!]);
        var received = await (await ReceiveAsync(order, 2, serials: ["S-1", "S-2"])).ReadAsync<ReceiptPosted>();
        var taken = await ReceiveAsync(order, 1, serials: ["S-2"]);

        await tooMany.AssertProblemAsync(HttpStatusCode.BadRequest, "serial_numbers_mismatch");
        await tooFew.AssertProblemAsync(HttpStatusCode.BadRequest, "serial_numbers_mismatch");
        await twice.AssertProblemAsync(HttpStatusCode.BadRequest, "duplicate_serial_number");
        await missing.AssertProblemAsync(HttpStatusCode.BadRequest, "invalid_serial_number");
        Assert.Equal(["S-1", "S-2"], received.SerialNumbers);
        await taken.AssertProblemAsync(HttpStatusCode.Conflict, "serial_number_taken");
        Assert.Equal([("S-1", "IN_STOCK", "In stock"), ("S-2", "IN_STOCK", "In stock")], (await UnitsAsync(order)).Select(unit => (unit.SerialNumber, unit.Status, unit.StatusLabel)));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Items_without_serial_numbers_take_none()
    {
        var (_, order) = await OrderAsync();

        var response = await ReceiveAsync(order, 1, serials: ["S-1"]);

        await response.AssertProblemAsync(HttpStatusCode.BadRequest, "serial_numbers_not_allowed");
    }

    // SAL-16 is Sales' rule: this checks what P2M gives Sales for it.

    [Fact]
    public async Task Sales_ships_serialized_units_that_are_in_stock()
    {
        var (factory, order) = await OrderAsync(serialized: true);
        await (await ReceiveAsync(order, 2, serials: ["S-1", "S-2"])).ReadAsync<ReceiptPosted>();
        var sale = await api.NewSalesOrderLineAsync(factory.Table.ItemId, 2);

        var shipped = await ShipAsync(sale, factory.Table.ItemId, "S-1");
        var again = await ShipAsync(sale, factory.Table.ItemId, "S-1");
        var unknown = await ShipAsync(sale, factory.Table.ItemId, "S-9");
        var blank = await ShipAsync(sale, factory.Table.ItemId, " ");
        var padded = await ShipAsync(sale, factory.Table.ItemId, " S-2 "); // stored trimmed, found trimmed

        Assert.Equal(HttpStatusCode.Created, shipped.StatusCode);
        var shipment = await shipped.ReadAsync<int>();
        await again.AssertProblemAsync(HttpStatusCode.Conflict, "item_unit_not_in_stock");
        await unknown.AssertProblemAsync(HttpStatusCode.Conflict, "item_unit_not_in_stock");
        await blank.AssertProblemAsync(HttpStatusCode.BadRequest, "invalid_serial_number");
        var second = await padded.ReadAsync<int>();
        Assert.Equal([("S-1", "SHIPPED", (int?)shipment), ("S-2", "SHIPPED", (int?)second)], (await UnitsAsync(order)).Select(unit => (unit.SerialNumber, unit.Status, unit.ShipmentId)));
        Assert.Equal(0m, await api.StockAsync(Main, factory.Table.ItemId)); // the refused shipments moved nothing
        await api.AssertConsistentAsync();
    }

    private Task<HttpResponseMessage> ReceiveAsync(ProductionOrderDetails order, decimal quantity, DateOnly? on = null, string[]? serials = null) =>
        production.PostWithKeyAsync($"/api/production-orders/{order.ProductionOrderId}/receipts", new ReceiptRequest(Main, quantity, on, serials, null));

    private Task<HttpResponseMessage> IssueAsync(ProductionOrderDetails order, int itemId, decimal quantity, DateOnly? on = null) =>
        production.PostWithKeyAsync($"/api/production-orders/{order.ProductionOrderId}/material-issues", new MaterialRequest(itemId, Main, quantity, on));

    private Task<HttpResponseMessage> ReturnAsync(ProductionOrderDetails order, int itemId, decimal quantity, DateOnly? on = null) =>
        production.PostWithKeyAsync($"/api/production-orders/{order.ProductionOrderId}/material-returns", new MaterialRequest(itemId, Main, quantity, on));

    private Task<HttpResponseMessage> ShipAsync(int orderLineId, int itemId, params string[] serials) =>
        production.PostAsJsonAsync("/test/manufacturing/shipments", new ShipUnits(orderLineId, itemId, Main, serials), Cancel);

    private async Task<IReadOnlyList<ItemUnitDetails>> UnitsAsync(ProductionOrderDetails order) =>
        (await production.GetFromJsonAsync<Paged<ItemUnitDetails>>($"/api/item-units?productionOrderId={order.ProductionOrderId}", Cancel))!.Items;

    private Task<decimal> AssignedAsync(int planLineId) =>
        api.QueryAsync<decimal>("SELECT assigned_quantity FROM planning.production_plan_line WHERE production_plan_line_id = $1", planLineId);
}
