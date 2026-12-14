using System.Net;
using Erp.IntegrationTests.Infrastructure;
using Erp.Manufacturing.Features.Orders;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Manufacturing;

/// <summary>Material issued to production orders and returned from them, and cancelling an order (MFG-14, MFG-15, MFG-21).</summary>
public sealed class MaterialTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const int Main = 1; // DEPO-ANA
    private const int Bursa = 2; // WH-BURSA
    private static readonly DateOnly Started = new(2026, 12, 1);
    private static readonly DateOnly OpeningCount = new(2026, 10, 1);

    private readonly HttpClient production = api.LoginAs(ErpRoles.Production);
    private readonly HttpClient admin = api.LoginAs(ErpRoles.Admin);

    /// <summary>
    /// An order for 4 tables of the shared factory, released and (unless asked not to) started on 1 December 2026. It
    /// requires 2 packs of screws and 0.44 m3 of wood; the main warehouse has held 10 packs and 2 m3 since 1 October.
    /// </summary>
    private async Task<(ProductionData.Factory Factory, ProductionOrderDetails Order)> OrderAsync(bool release = true, bool start = true)
    {
        var factory = await api.ApprovedPlanAsync(admin, production);
        // Counted on 1 October, so issues dated before today find the stock there (INV-5).
        await production.CountAsync(Main, factory.Screws.ItemId, 10, OpeningCount);
        await production.CountAsync(Main, factory.Wood.ItemId, 2, OpeningCount);
        var order = await (await production.CreateOrderAsync(factory.LineId, 4)).ReadAsync<ProductionOrderDetails>();
        if (release)
        {
            await (await production.OrderActionAsync(order.ProductionOrderId, "release")).ReadAsync<ProductionOrderDetails>();
        }
        if (release && start)
        {
            await (await production.OrderActionAsync(order.ProductionOrderId, "start", Started)).ReadAsync<ProductionOrderDetails>();
        }
        return (factory, order);
    }

    [Fact]
    public async Task Issuing_takes_material_from_stock_into_the_order()
    {
        var (factory, order) = await OrderAsync();

        var screws = await IssueAsync(order, factory.Screws.ItemId, 2);
        var wood = await IssueAsync(order, factory.Wood.ItemId, 0.44m);

        Assert.Equal(HttpStatusCode.Created, screws.StatusCode);
        var posted = await screws.ReadAsync<MaterialPosted>();
        Assert.Equal((2m, 2m), (posted.IssuedQuantity, posted.RequiredQuantity));
        Assert.Equal(HttpStatusCode.Created, wood.StatusCode);
        Assert.Equal((8m, 1.56m), (await api.StockAsync(Main, factory.Screws.ItemId), await api.StockAsync(Main, factory.Wood.ItemId)));
        Assert.Equal([2m, 0.44m], (await OrderOf(order)).Components.Select(component => component.IssuedQuantity));
        await api.AssertConsistentAsync();
    }

    // MFG-14: material is issued only to released or in-progress orders, and not before an order's actual start.

    [Fact]
    [Trait("Rule", "MFG-14")]
    public async Task Issue_to_a_planned_not_released_order()
    {
        var (factory, order) = await OrderAsync(release: false);

        var response = await IssueAsync(order, factory.Screws.ItemId, 1);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "order_not_open_for_material");
        Assert.Equal(10m, await api.StockAsync(Main, factory.Screws.ItemId));
    }

    [Fact]
    [Trait("Rule", "MFG-14")]
    public async Task Issue_to_a_completed_order()
    {
        // Sample data: UE-2026-0001 is completed; HM-0001 is one of its components.
        var order = await api.QueryAsync<int>("SELECT production_order_id FROM production.production_order WHERE order_no = 'UE-2026-0001'");
        var wood = await api.QueryAsync<int>("SELECT item_id FROM core.item WHERE item_code = 'HM-0001'");

        var response = await production.PostWithKeyAsync($"/api/production-orders/{order}/material-issues", new MaterialRequest(wood, Main, 0.001m, null));

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "order_not_open_for_material");
    }

    [Fact]
    [Trait("Rule", "MFG-14")]
    public async Task Issue_before_the_order_started()
    {
        var (factory, order) = await OrderAsync();
        var (other, released) = await OrderAsync(start: false);

        var tooEarly = await IssueAsync(order, factory.Screws.ItemId, 1, Started.AddDays(-1));
        var beforeAnyStart = await IssueAsync(released, other.Screws.ItemId, 1, new DateOnly(2026, 11, 1)); // not started yet: no start to be before

        await tooEarly.AssertProblemAsync(HttpStatusCode.Conflict, "material_before_start");
        Assert.Equal(HttpStatusCode.Created, beforeAnyStart.StatusCode);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-14")]
    public async Task An_order_with_material_issued_starts_no_later_than_the_first_issue()
    {
        var (factory, released) = await OrderAsync(start: false);
        await (await IssueAsync(released, factory.Screws.ItemId, 1, new DateOnly(2026, 11, 10))).ReadAsync<MaterialPosted>();
        await (await IssueAsync(released, factory.Wood.ItemId, 0.1m, new DateOnly(2026, 11, 5))).ReadAsync<MaterialPosted>();

        var tooLate = await production.OrderActionAsync(released.ProductionOrderId, "start", new DateOnly(2026, 11, 6));
        var started = await (await production.OrderActionAsync(released.ProductionOrderId, "start", new DateOnly(2026, 11, 5))).ReadAsync<ProductionOrderDetails>();

        await tooLate.AssertProblemAsync(HttpStatusCode.Conflict, "start_after_material_issued");
        Assert.Equal(("IN_PROGRESS", (DateOnly?)new DateOnly(2026, 11, 5)), (started.Status, started.ActualStartDate));
        await api.AssertConsistentAsync();
    }

    // MFG-15: issued material can't exceed the required quantity.

    [Fact]
    [Trait("Rule", "MFG-15")]
    public async Task Issue_above_required_quantity()
    {
        var (factory, order) = await OrderAsync(); // 2 packs of screws required

        var tooMuch = await IssueAsync(order, factory.Screws.ItemId, 3);
        await (await IssueAsync(order, factory.Screws.ItemId, 2)).ReadAsync<MaterialPosted>();
        var oneMore = await IssueAsync(order, factory.Screws.ItemId, 1);

        await tooMuch.AssertProblemAsync(HttpStatusCode.Conflict, "issue_exceeds_requirement");
        await oneMore.AssertProblemAsync(HttpStatusCode.Conflict, "issue_exceeds_requirement");
        Assert.Equal(8m, await api.StockAsync(Main, factory.Screws.ItemId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-15")]
    public async Task Issues_at_once_take_no_more_than_required()
    {
        var (factory, order) = await OrderAsync(); // 2 packs of screws required, 10 in stock

        var responses = await Http.ParallelAsync(20, _ => IssueAsync(order, factory.Screws.ItemId, 1));

        Assert.Equal(2, responses.Count(response => response.StatusCode == HttpStatusCode.Created));
        foreach (var refused in responses.Where(response => response.StatusCode != HttpStatusCode.Created))
        {
            await refused.AssertProblemAsync(HttpStatusCode.Conflict, "issue_exceeds_requirement");
        }
        Assert.Equal(8m, await api.StockAsync(Main, factory.Screws.ItemId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task An_issue_needs_stock_whole_units_and_a_component_of_the_order()
    {
        var (factory, order) = await OrderAsync();

        await (await IssueAsync(order, factory.Wood.ItemId, 0.1m, location: Bursa)).AssertProblemAsync(HttpStatusCode.Conflict, "insufficient_stock");
        await (await IssueAsync(order, factory.Screws.ItemId, 0.5m)).AssertProblemAsync(HttpStatusCode.BadRequest, "fractional_quantity");
        await (await IssueAsync(order, factory.Table.ItemId, 1)).AssertProblemAsync(HttpStatusCode.BadRequest, "component_not_in_order");
        Assert.All((await OrderOf(order)).Components, component => Assert.Equal(0m, component.IssuedQuantity));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Unused_material_is_returned_to_any_location()
    {
        var (factory, order) = await OrderAsync();
        await (await IssueAsync(order, factory.Wood.ItemId, 0.44m)).ReadAsync<MaterialPosted>();

        var returned = await (await ReturnAsync(order, factory.Wood.ItemId, 0.1m, Bursa)).ReadAsync<MaterialPosted>();
        var tooMuch = await ReturnAsync(order, factory.Wood.ItemId, 0.5m, Main);

        Assert.Equal(0.34m, returned.IssuedQuantity);
        Assert.Equal((1.56m, 0.1m), (await api.StockAsync(Main, factory.Wood.ItemId), await api.StockAsync(Bursa, factory.Wood.ItemId)));
        await tooMuch.AssertProblemAsync(HttpStatusCode.Conflict, "return_exceeds_issued");
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Material_comes_back_only_after_it_was_issued()
    {
        var (factory, order) = await OrderAsync(); // started on 1 December
        await (await IssueAsync(order, factory.Screws.ItemId, 2, new DateOnly(2026, 12, 8))).ReadAsync<MaterialPosted>();

        var beforeTheIssue = await ReturnAsync(order, factory.Screws.ItemId, 1, Main, new DateOnly(2026, 12, 3));
        var cancelBeforeTheIssue = await production.OrderActionAsync(order.ProductionOrderId, "cancel", new DateOnly(2026, 12, 3));
        var sameDay = await (await ReturnAsync(order, factory.Screws.ItemId, 1, Main, new DateOnly(2026, 12, 8))).ReadAsync<MaterialPosted>();

        await beforeTheIssue.AssertProblemAsync(HttpStatusCode.Conflict, "return_exceeds_issued");
        await cancelBeforeTheIssue.AssertProblemAsync(HttpStatusCode.Conflict, "return_exceeds_issued");
        Assert.Equal(1m, sameDay.IssuedQuantity);
        Assert.Equal("IN_PROGRESS", (await OrderOf(order)).Status);
        await api.AssertConsistentAsync();
    }

    // MFG-21: cancelling an order returns its unused materials to stock.

    [Fact]
    [Trait("Rule", "MFG-21")]
    public async Task Cancelling_an_order_returns_its_material_to_where_it_came_from()
    {
        var (factory, order) = await OrderAsync();
        await (await IssueAsync(order, factory.Screws.ItemId, 2)).ReadAsync<MaterialPosted>();
        await (await IssueAsync(order, factory.Wood.ItemId, 0.44m)).ReadAsync<MaterialPosted>();
        await (await ReturnAsync(order, factory.Wood.ItemId, 0.1m, Bursa)).ReadAsync<MaterialPosted>();

        var cancelled = await (await production.OrderActionAsync(order.ProductionOrderId, "cancel")).ReadAsync<ProductionOrderDetails>();

        // The 0.34 m3 of wood still issued and the 2 packs of screws go back to the main warehouse, where they came from.
        Assert.Equal(("CANCELLED", "Cancelled"), (cancelled.Status, cancelled.StatusLabel));
        Assert.All(cancelled.Components, component => Assert.Equal(0m, component.IssuedQuantity));
        Assert.Equal((10m, 1.9m, 0.1m),
            (await api.StockAsync(Main, factory.Screws.ItemId), await api.StockAsync(Main, factory.Wood.ItemId), await api.StockAsync(Bursa, factory.Wood.ItemId)));
        Assert.Equal(0m, await api.QueryAsync<decimal>("SELECT assigned_quantity FROM planning.production_plan_line WHERE production_plan_line_id = $1", factory.LineId));
        Assert.Equal(HttpStatusCode.Created, (await production.CreateOrderAsync(factory.LineId, 10)).StatusCode); // the whole line is free again
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-21")]
    public async Task Only_unfinished_orders_are_cancelled_and_not_before_they_started()
    {
        var (_, planned) = await OrderAsync(release: false);
        var (_, started) = await OrderAsync();
        var completed = await api.QueryAsync<int>("SELECT production_order_id FROM production.production_order WHERE order_no = 'UE-2026-0001'");

        var beforeStart = await production.OrderActionAsync(started.ProductionOrderId, "cancel", Started.AddDays(-1));
        var cancelled = await (await production.OrderActionAsync(planned.ProductionOrderId, "cancel")).ReadAsync<ProductionOrderDetails>();
        var again = await production.OrderActionAsync(planned.ProductionOrderId, "cancel");
        var done = await production.OrderActionAsync(completed, "cancel");

        await beforeStart.AssertProblemAsync(HttpStatusCode.Conflict, "material_before_start");
        Assert.Equal("CANCELLED", cancelled.Status);
        await again.AssertProblemAsync(HttpStatusCode.Conflict, "order_finished");
        await done.AssertProblemAsync(HttpStatusCode.Conflict, "order_finished");
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-21")]
    public async Task An_order_is_not_cancelled_on_a_future_day_whether_it_holds_material_or_not()
    {
        var (planned, nothingIssued) = await OrderAsync(release: false);
        var (started, holdsMaterial) = await OrderAsync();
        await (await IssueAsync(holdsMaterial, started.Screws.ItemId, 2)).ReadAsync<MaterialPosted>();
        var tomorrow = DateOnly.FromDateTime(DateTime.Today).AddDays(1);

        var withoutReturns = await production.OrderActionAsync(nothingIssued.ProductionOrderId, "cancel", tomorrow);
        var withReturns = await production.OrderActionAsync(holdsMaterial.ProductionOrderId, "cancel", tomorrow);

        await withoutReturns.AssertProblemAsync(HttpStatusCode.BadRequest, "posting_date_in_future");
        await withReturns.AssertProblemAsync(HttpStatusCode.BadRequest, "posting_date_in_future");
        Assert.Equal(("PLANNED", "IN_PROGRESS"), ((await OrderOf(nothingIssued)).Status, (await OrderOf(holdsMaterial)).Status));
        Assert.Equal((4m, 4m), (await AssignedAsync(planned.LineId), await AssignedAsync(started.LineId))); // still taken up by the orders
        Assert.Equal(8m, await api.StockAsync(Main, started.Screws.ItemId)); // the 2 packs stay issued
        await api.AssertConsistentAsync();
    }

    private Task<decimal> AssignedAsync(int planLineId) =>
        api.QueryAsync<decimal>("SELECT assigned_quantity FROM planning.production_plan_line WHERE production_plan_line_id = $1", planLineId);

    private Task<HttpResponseMessage> IssueAsync(ProductionOrderDetails order, int itemId, decimal quantity, DateOnly? on = null, int location = Main) =>
        production.PostWithKeyAsync($"/api/production-orders/{order.ProductionOrderId}/material-issues", new MaterialRequest(itemId, location, quantity, on));

    private Task<HttpResponseMessage> ReturnAsync(ProductionOrderDetails order, int itemId, decimal quantity, int location, DateOnly? on = null) =>
        production.PostWithKeyAsync($"/api/production-orders/{order.ProductionOrderId}/material-returns", new MaterialRequest(itemId, location, quantity, on));

    private async Task<ProductionOrderDetails> OrderOf(ProductionOrderDetails order) =>
        await (await production.GetAsync($"/api/production-orders/{order.ProductionOrderId}", TestContext.Current.CancellationToken)).ReadAsync<ProductionOrderDetails>();
}
