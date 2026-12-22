using System.Net;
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
        }
        Assert.Equal(blocked ? "CONFIRMED" : "CANCELLED",
            await api.QueryAsync<string>("SELECT status FROM sales.sales_order WHERE order_id = $1", order));
        Assert.Equal(0L, await api.QueryAsync<long>(
            "SELECT count(*) FROM sales.shipment WHERE order_line_id = $1", line));
    }
}
