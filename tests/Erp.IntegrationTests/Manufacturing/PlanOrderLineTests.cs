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
/// Plan lines saved for customer orders, and the planned quantity Sales keeps for them (MFG-7, MFG-8).
/// <para>
/// Every change to a draft's line for an order line goes to Sales through <see cref="ISalesPlanning"/>, in the same
/// command. Sales keeps the total in sales_order_line.planned_quantity and refuses more than was ordered
/// (409 planned_within_ordered); then nothing of the command is saved. So these tests check the order line's planned
/// quantity, and end with <c>AssertConsistentAsync</c>, which compares it with the plan lines.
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
        Assert.Equal(5m, await api.PlannedForSaleAsync(sale));
        await api.AssertConsistentAsync();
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
        var draft = await production.NewPlanAsync();
        await (await production.AddPlanLineAsync(draft.PlanId, table.ItemId, 1, half)).ReadAsync<PlanDetails>();
        await (await production.AddPlanLineAsync(draft.PlanId, table.ItemId, 3, full)).ReadAsync<PlanDetails>();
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
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-8")]
    public async Task Plan_line_above_ordered_quantity()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var sale = await api.NewSalesOrderLineAsync(table.ItemId, 5);
        var plan = await production.NewPlanAsync();
        var other = await production.NewPlanAsync();

        var tooMany = await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 6, sale);
        var line = (await (await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 3, sale)).ReadAsync<PlanDetails>()).Lines.Single();
        var inOtherPlan = await production.AddPlanLineAsync(other.PlanId, table.ItemId, 3, sale); // 3 + 3: the limit counts every plan
        var raised = await production.PutAsJsonAsync($"/api/production-plans/{plan.PlanId}/lines/{line.PlanLineId}",
            new PlanLineRequest(table.ItemId, sale, 6, new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 10)), Cancel);

        // Sales refuses more than the 5 ordered, and the plan lines stay as they were.
        await tooMany.AssertProblemAsync(HttpStatusCode.Conflict, "planned_within_ordered");
        await inOtherPlan.AssertProblemAsync(HttpStatusCode.Conflict, "planned_within_ordered");
        await raised.AssertProblemAsync(HttpStatusCode.Conflict, "planned_within_ordered");
        Assert.Equal(3m, (await production.GetPlanAsync(plan.PlanId)).Lines.Single().PlannedQuantity);
        Assert.Empty((await production.GetPlanAsync(other.PlanId)).Lines);
        Assert.Equal(3m, await api.PlannedForSaleAsync(sale));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-8")]
    public async Task Plan_lines_at_once_take_no_more_than_ordered()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var sale = await api.NewSalesOrderLineAsync(table.ItemId, 5);
        // One draft plan per request: requests on the same plan would wait for its lock, so these meet only at Sales'
        // lock on the order line.
        var plans = new List<int>();
        for (var i = 0; i < 20; i++)
        {
            plans.Add((await production.NewPlanAsync()).PlanId);
        }

        var responses = await Http.ParallelAsync(20, number => production.AddPlanLineAsync(plans[number - 1], table.ItemId, 1, sale));

        Assert.Equal(5, responses.Count(response => response.StatusCode == HttpStatusCode.Created));
        foreach (var refused in responses.Where(response => response.StatusCode != HttpStatusCode.Created))
        {
            await refused.AssertProblemAsync(HttpStatusCode.Conflict, "planned_within_ordered");
        }
        // A refused request leaves its plan empty, and the five lines add up to what Sales saved.
        for (var i = 0; i < 20; i++)
        {
            var lines = (await production.GetPlanAsync(plans[i])).Lines;
            Assert.Equal(responses[i].StatusCode == HttpStatusCode.Created ? 1 : 0, lines.Count);
        }
        Assert.Equal(5m, await api.PlannedForSaleAsync(sale));
        Assert.Equal(5m, await api.QueryAsync<decimal>(
            "SELECT sum(planned_quantity) FROM planning.production_plan_line WHERE sales_order_line_id = $1", sale));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-8")]
    public async Task Moving_a_line_to_a_fully_planned_order_line()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var first = await api.NewSalesOrderLineAsync(table.ItemId, 10);
        var full = await api.NewSalesOrderLineAsync(table.ItemId, 4);
        var plan = await production.NewPlanAsync();
        var line = (await (await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 3, first)).ReadAsync<PlanDetails>()).Lines.Single();
        var other = await production.NewPlanAsync();
        await (await production.AddPlanLineAsync(other.PlanId, table.ItemId, 4, full)).ReadAsync<PlanDetails>(); // all 4 planned

        var moved = await production.PutAsJsonAsync($"/api/production-plans/{plan.PlanId}/lines/{line.PlanLineId}",
            new PlanLineRequest(table.ItemId, full, 3, new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 10)), Cancel);

        // Sales refuses the 3 on the full line, so the 3 taken off the first line come back too: nothing changed.
        await moved.AssertProblemAsync(HttpStatusCode.Conflict, "planned_within_ordered");
        var kept = (await production.GetPlanAsync(plan.PlanId)).Lines.Single();
        Assert.Equal((line.PlanLineId, first, 3m), (kept.PlanLineId, kept.SalesOrderLineId, kept.PlannedQuantity));
        Assert.Equal((3m, 4m), (await api.PlannedForSaleAsync(first), await api.PlannedForSaleAsync(full)));
        await api.AssertConsistentAsync();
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
        await Planned(3, 0);

        await Change(line.PlanLineId, first, 5);
        await Planned(5, 0);
        await Change(line.PlanLineId, first, 5); // the same again
        await Planned(5, 0);
        await Change(line.PlanLineId, second, 4); // moved to the second order line
        await Planned(0, 4);
        await (await production.DeleteAsync($"/api/production-plans/{plan.PlanId}/lines/{line.PlanLineId}", Cancel)).ReadAsync<PlanDetails>();
        await Planned(0, 0);
        await (await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 7, first)).ReadAsync<PlanDetails>();
        await Planned(7, 0);
        Assert.Equal(HttpStatusCode.NoContent, (await production.DeleteAsync($"/api/production-plans/{plan.PlanId}", Cancel)).StatusCode);
        await Planned(0, 0);

        async Task Change(int lineId, int sale, decimal quantity) =>
            await (await production.PutAsJsonAsync($"/api/production-plans/{plan.PlanId}/lines/{lineId}",
                new PlanLineRequest(table.ItemId, sale, quantity, new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 10)), Cancel)).ReadAsync<PlanDetails>();

        async Task Planned(decimal onFirst, decimal onSecond)
        {
            Assert.Equal((onFirst, onSecond), (await api.PlannedForSaleAsync(first), await api.PlannedForSaleAsync(second)));
            await api.AssertConsistentAsync();
        }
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
        Assert.Equal(3m, await api.PlannedForSaleAsync(factory.SalesOrderLineId!.Value)); // 10 when the line was added; 3 made
        await api.AssertConsistentAsync();
    }
}
