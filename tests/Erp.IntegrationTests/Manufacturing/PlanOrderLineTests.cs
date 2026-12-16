using System.Net;
using System.Net.Http.Json;
using Erp.IntegrationTests.Infrastructure;
using Erp.Manufacturing.Features.Plans;
using Erp.Shared.Contracts.Sales;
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
}
