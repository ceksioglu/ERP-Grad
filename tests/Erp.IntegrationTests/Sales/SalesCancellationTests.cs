using System.Net;
using System.Net.Http.Json;
using Erp.IntegrationTests.Infrastructure;
using Erp.IntegrationTests.Manufacturing;
using Erp.Sales.Features.Orders;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Sales;

public sealed class SalesCancellationTests(ErpApi api) : IClassFixture<ErpApi>
{
    private readonly HttpClient sales = api.LoginAs(ErpRoles.Sales);
    private readonly HttpClient production = api.LoginAs(ErpRoles.Production);

    [Theory, Trait("Rule", "SAL-2")]
    [InlineData(null, null, 0, false)]
    [InlineData("DRAFT", null, 0, true)]
    [InlineData("APPROVED", null, 0, true)]
    [InlineData("CLOSED", null, 0, false)]
    [InlineData("CLOSED", "COMPLETED", 1, true)]
    [InlineData("CLOSED", "PLANNED", 0, true)]
    public async Task Cancellation_checks_linked_production_on_the_same_database(
        string? planStatus, string? productionStatus, int received, bool blocked)
    {
        var item = await api.QueryAsync<int>(
            "SELECT item_id FROM core.item WHERE item_code = 'MM-0002'");
        var line = await api.NewSalesOrderLineAsync(item, 5);
        var order = await api.QueryAsync<int>(
            "SELECT order_id FROM sales.sales_order_line WHERE order_line_id = $1", line);
        string? planNo = null;
        if (planStatus is not null)
        {
            var plan = await production.NewPlanAsync();
            planNo = plan.PlanNo;
            using var add = await production.AddPlanLineAsync(plan.PlanId, item, 5, line);
            Assert.Equal(HttpStatusCode.Created, add.StatusCode);
            if (planStatus != "DRAFT")
                await api.ExecuteAsync(
                    "UPDATE planning.production_plan SET status=$1, approved_by=created_by WHERE production_plan_id=$2",
                    planStatus, plan.PlanId);
            if (productionStatus is not null)
                await api.ExecuteAsync(
                    """
                    INSERT INTO production.production_order
                        (order_no, production_plan_line_id, item_id, bom_id, routing_id, planned_quantity,
                         received_quantity, status, planned_start_date, planned_finish_date, actual_start_date,
                         actual_finish_date, responsible_employee_id)
                    SELECT $1, line.production_plan_line_id, line.item_id,
                           (SELECT min(bom_id) FROM engineering.bom WHERE item_id=line.item_id),
                           (SELECT min(routing_id) FROM engineering.routing WHERE item_id=line.item_id),
                           5, $2, $3, line.planned_start_date, line.planned_finish_date,
                           CASE WHEN $3='COMPLETED' THEN line.planned_start_date END,
                           CASE WHEN $3='COMPLETED' THEN line.planned_finish_date END, plan.created_by
                    FROM planning.production_plan_line line
                    JOIN planning.production_plan plan USING (production_plan_id)
                    WHERE line.production_plan_id=$4
                    """,
                    "C-" + Guid.NewGuid().ToString("N")[..12], received, productionStatus, plan.PlanId);
        }
        var eligibilityRoute = $"/api/sales-orders/{order}/cancellation-eligibility";
        var eligibility = await sales.GetFromJsonAsync<OrderCancellationEligibility>(eligibilityRoute, TestContext.Current.CancellationToken);
        Assert.NotNull(eligibility);
        Assert.Equal(!blocked, eligibility.CanCancel);
        Assert.Equal(blocked ? "sales_cancellation_production_plan" : null, eligibility.ReasonCode);
        Assert.Equal(blocked ? planNo : null, eligibility.PlanNo);
        Assert.Equal("CONFIRMED", await api.QueryAsync<string>("SELECT status FROM sales.sales_order WHERE order_id = $1", order));
        var route = $"/api/sales-orders/{order}/cancellation";
        var key = Guid.NewGuid();
        using var response = await sales.PostWithKeyAsync(route, new { }, key);
        if (blocked)
        {
            var problem = await response.AssertProblemAsync(HttpStatusCode.Conflict, "sales_cancellation_production_plan");
            Assert.Contains(planNo!, problem.GetProperty("title").GetString()!);
        }
        else
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var cancelled = await response.ReadAsync<OrderHeader>();
            Assert.Equal("CANCELLED", cancelled.Status);
            using var replay = await sales.PostWithKeyAsync(route, new { }, key);
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal(cancelled, await replay.ReadAsync<OrderHeader>());
            var after = await sales.GetFromJsonAsync<OrderCancellationEligibility>(eligibilityRoute, TestContext.Current.CancellationToken);
            Assert.Equal(new OrderCancellationEligibility(false, "sales_cancellation_requires_confirmed_order", null), after);
        }
        Assert.Equal(blocked ? "CONFIRMED" : "CANCELLED",
            await api.QueryAsync<string>("SELECT status FROM sales.sales_order WHERE order_id = $1", order));
        Assert.Equal(0L, await api.QueryAsync<long>(
            "SELECT count(*) FROM sales.shipment WHERE order_line_id = $1", line));
    }
    [Fact]
    public async Task Cancellation_eligibility_refuses_shipped_order_and_read_only_role()
    {
        var ct = TestContext.Current.CancellationToken;
        var order = await api.QueryAsync<int>("SELECT l.order_id FROM sales.shipment s JOIN sales.sales_order_line l USING(order_line_id) LIMIT 1");
        var route = $"/api/sales-orders/{order}/cancellation-eligibility";
        Assert.Equal(new OrderCancellationEligibility(false, "sales_cancellation_shipment_exists", null),
            await sales.GetFromJsonAsync<OrderCancellationEligibility>(route, ct));
        using var denied = await production.GetAsync(route, ct);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var missing = await sales.GetAsync("/api/sales-orders/2147483647/cancellation-eligibility", ct);
        await missing.AssertProblemAsync(HttpStatusCode.NotFound, "sales_order_not_found");
    }


    [Fact]
    [Trait("Rule", "SAL-2")]
    public async Task Cancellation_and_new_linked_plan_line_cannot_both_succeed()
    {
        var item = await api.QueryAsync<int>("SELECT item_id FROM core.item WHERE item_code = 'MM-0002'");
        for (var pass = 0; pass < 8; pass++)
        {
            var line = await api.NewSalesOrderLineAsync(item, 5);
            var order = await api.QueryAsync<int>("SELECT order_id FROM sales.sales_order_line WHERE order_line_id = $1", line);
            var plan = await production.NewPlanAsync();
            var cancel = sales.PostWithKeyAsync($"/api/sales-orders/{order}/cancellation", new { });
            var add = production.AddPlanLineAsync(plan.PlanId, item, 5, line);
            await Task.WhenAll(cancel, add);
            using var cancelled = await cancel;
            using var added = await add;
            var status = await api.QueryAsync<string>("SELECT status FROM sales.sales_order WHERE order_id = $1", order);
            var links = await api.QueryAsync<long>(
                "SELECT count(*) FROM planning.production_plan_line WHERE sales_order_line_id = $1", line);
            if (cancelled.IsSuccessStatusCode)
            {
                Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
                await added.AssertProblemAsync(HttpStatusCode.Conflict, "sales_order_not_confirmed");
                Assert.Equal(("CANCELLED", 0L, 0m), (status, links, await api.PlannedForSaleAsync(line)));
            }
            else
            {
                Assert.Equal(HttpStatusCode.Created, added.StatusCode);
                await cancelled.AssertProblemAsync(HttpStatusCode.Conflict, "sales_cancellation_production_plan");
                Assert.Equal(("CONFIRMED", 1L, 5m), (status, links, await api.PlannedForSaleAsync(line)));
            }
        }
    }
}
