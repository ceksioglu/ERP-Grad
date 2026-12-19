using System.Net;
using System.Net.Http.Json;
using Erp.IntegrationTests.Infrastructure;
using Erp.Manufacturing.Features.Orders;
using Erp.Manufacturing.Features.Plans;
using Erp.Shared.Contracts.Sales;
using Erp.Shared.Queries;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Manufacturing;

/// <summary>
/// Plan lines saved for customer orders, and what they ask Sales to plan (MFG-7, MFG-8).
/// <para>
/// Sales keeps each order line's planned quantity (planned_within_ordered) through <see cref="ISalesPlanning"/>, which is
/// still the stand-in on this branch: it records the call and changes nothing. So these tests check what P2M asks for,
/// and they can't end with <c>AssertConsistentAsync</c>: it would rightly report that the order lines' planned
/// quantities don't match their plan lines. At integration, with gmgunel's real ISalesPlanning, add that check here and
/// expect Sales' 409 for a line above the ordered quantity.
/// </para>
/// </summary>
public sealed class PlanOrderLineTests(ErpApi api) : IClassFixture<ErpApi>
{
    private readonly HttpClient production = api.LoginAs(ErpRoles.Production);
    private readonly HttpClient admin = api.LoginAs(ErpRoles.Admin);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Production_plans_a_line_for_a_customer_order()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var sale = await api.NewSalesOrderLineAsync(table.ItemId, 5);
        var plan = await production.NewPlanAsync();

        var response = await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 5, sale);
        var line = (await response.ReadAsync<PlanDetails>()).Lines.Single();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal((sale, 5m), (line.SalesOrderLineId, line.PlannedQuantity));
        Assert.StartsWith("SO-", line.SalesOrderNo);
        Assert.Equal([5m], PlannedQuantityCalls(sale));
    }

    [Fact]
    public async Task Order_lines_to_plan_are_confirmed_ones_with_quantity_left()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var bought = await admin.NewItemAsync(manufacturable: false, consumable: false);
        var open = await api.NewSalesOrderLineAsync(table.ItemId, 5);
        var half = await api.NewSalesOrderLineAsync(table.ItemId, 4);
        var full = await api.NewSalesOrderLineAsync(table.ItemId, 3);
        await api.NewSalesOrderLineAsync(table.ItemId, 2, status: "DRAFT");
        await api.NewSalesOrderLineAsync(bought.ItemId, 2);
        // Sales keeps the planned quantity; its stand-in on this branch doesn't, so set it here.
        await api.ExecuteAsync(
            "UPDATE sales.sales_order_line SET planned_quantity = CASE WHEN order_line_id = $1 THEN 1 ELSE 3 END WHERE order_line_id IN ($1, $2)",
            half, full);
        var orderNo = await api.QueryAsync<string>(
            "SELECT o.order_no FROM sales.sales_order o JOIN sales.sales_order_line l USING (order_id) WHERE l.order_line_id = $1", half);

        var lines = await production.GetFromJsonAsync<Paged<OrderLineToPlan>>($"/api/production-plans/order-lines?itemId={table.ItemId}", Cancel);
        var notMade = await production.GetFromJsonAsync<Paged<OrderLineToPlan>>($"/api/production-plans/order-lines?itemId={bought.ItemId}", Cancel);
        var found = await production.GetFromJsonAsync<Paged<OrderLineToPlan>>($"/api/production-plans/order-lines?search={orderNo[3..]}", Cancel);

        Assert.Equal(
            [(open, 5m, 0m, 5m), (half, 4m, 1m, 3m)],
            lines!.Items.OrderBy(line => line.SalesOrderLineId).Select(line => (line.SalesOrderLineId, line.Quantity, line.PlannedQuantity, line.LeftToPlan)));
        Assert.All(lines.Items, line => Assert.Equal((table.ItemCode, "PIECE", 1), (line.ItemCode, line.UnitCode, line.LineNo)));
        Assert.Empty(notMade!.Items);
        Assert.Equal([(half, orderNo)], found!.Items.Select(line => (line.SalesOrderLineId, line.SalesOrderNo)));
    }

    [Fact]
    [Trait("Rule", "MFG-7")]
    public async Task A_line_may_start_on_the_order_date()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var sale = await api.NewSalesOrderLineAsync(table.ItemId, 4, orderedOn: new DateOnly(2027, 2, 15));
        var plan = await production.NewPlanAsync();

        var sameDay = await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 4, sale, new DateOnly(2027, 2, 15), new DateOnly(2027, 2, 20));

        Assert.Equal(HttpStatusCode.Created, sameDay.StatusCode);
    }

    [Fact]
    [Trait("Rule", "MFG-8")]
    public async Task Plan_line_above_ordered_quantity()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var sale = await api.NewSalesOrderLineAsync(table.ItemId, 5);
        var plan = await production.NewPlanAsync();

        await (await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 6, sale)).ReadAsync<PlanDetails>();

        // Every unit planned for the order line goes to Sales, which refuses more than the 5 ordered.
        Assert.Equal([6m], PlannedQuantityCalls(sale));
    }

    [Fact]
    [Trait("Rule", "MFG-8")]
    public async Task Every_draft_change_moves_the_order_lines_planned_quantity()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var first = await api.NewSalesOrderLineAsync(table.ItemId, 10);
        var second = await api.NewSalesOrderLineAsync(table.ItemId, 10);
        var plan = await production.NewPlanAsync();
        var line = (await (await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 3, first)).ReadAsync<PlanDetails>()).Lines.Single();

        await Change(line.PlanLineId, first, 5); // +2
        await Change(line.PlanLineId, first, 5); // the same again: nothing
        await Change(line.PlanLineId, second, 4); // -5 on the first, +4 on the second
        await (await production.DeleteAsync($"/api/production-plans/{plan.PlanId}/lines/{line.PlanLineId}", Cancel)).ReadAsync<PlanDetails>(); // -4
        await (await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 7, first)).ReadAsync<PlanDetails>(); // +7
        Assert.Equal(HttpStatusCode.NoContent, (await production.DeleteAsync($"/api/production-plans/{plan.PlanId}", Cancel)).StatusCode); // -7

        Assert.Equal([3m, 2m, -5m, 7m, -7m], PlannedQuantityCalls(first));
        Assert.Equal([4m, -4m], PlannedQuantityCalls(second));

        async Task Change(int lineId, int sale, decimal quantity) =>
            await (await production.PutAsJsonAsync($"/api/production-plans/{plan.PlanId}/lines/{lineId}",
                new PlanLineRequest(table.ItemId, sale, quantity, new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 10)), Cancel)).ReadAsync<PlanDetails>();
    }

    [Fact]
    [Trait("Rule", "MFG-8")]
    public async Task Closing_a_plan_gives_back_what_its_orders_did_not_make()
    {
        var factory = await api.ApprovedPlanAsync(admin, production, sold: 10); // a plan line of 10 tables for the order line
        var started = new DateOnly(2026, 12, 1);
        var madeShort = await production.StartedOrderAsync(factory, 4, started);
        await production.ReceiveAsync(madeShort.ProductionOrderId, 3, started.AddDays(2));
        await (await production.OrderActionAsync(madeShort.ProductionOrderId, "complete", started.AddDays(3))).ReadAsync<ProductionOrderDetails>();
        var cancelled = await (await production.CreateOrderAsync(factory.LineId, 2)).ReadAsync<ProductionOrderDetails>();
        await (await production.OrderActionAsync(cancelled.ProductionOrderId, "cancel")).ReadAsync<ProductionOrderDetails>();

        var closed = await (await production.PostWithKeyAsync($"/api/production-plans/{factory.PlanId}/close", new { })).ReadAsync<PlanDetails>();

        Assert.Equal("CLOSED", closed.Status);
        Assert.Equal([10m, -7m], PlannedQuantityCalls(factory.SalesOrderLineId!.Value)); // 10 when the line was added; 3 made
    }

    private decimal[] PlannedQuantityCalls(int salesOrderLineId) => api.PlannedQuantityCalls(salesOrderLineId);
}
