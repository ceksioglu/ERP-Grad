using System.Net;
using System.Net.Http.Json;
using Erp.IntegrationTests.Infrastructure;
using Erp.Manufacturing.Features.Plans;
using Erp.Shared.Contracts.Fakes;
using Erp.Shared.Contracts.Sales;
using Erp.Shared.Users;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Manufacturing;

/// <summary>
/// Draft production plans and their lines (MFG-1, MFG-5 to MFG-7). Lines for customer orders that get saved are in
/// <see cref="PlanOrderLineTests"/>: no line in this class is planned for an order, so every test can check consistency.
/// </summary>
public sealed class PlanTests(ErpApi api) : IClassFixture<ErpApi>
{
    private readonly HttpClient production = api.LoginAs(ErpRoles.Production);
    private readonly HttpClient admin = api.LoginAs(ErpRoles.Admin);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Production_drafts_a_plan_with_lines_for_stock()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var chair = await admin.NewItemAsync(consumable: false);

        var created = await production.PostAsJsonAsync("/api/production-plans", new PlanRequest("Q1 2027", PlanningData.PeriodStart, PlanningData.PeriodEnd), Cancel);
        var plan = await created.ReadAsync<PlanDetails>();
        await (await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 10)).ReadAsync<PlanDetails>();
        var withLines = await (await production.AddPlanLineAsync(plan.PlanId, chair.ItemId, 4)).ReadAsync<PlanDetails>();

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal($"/api/production-plans/{plan.PlanId}", created.Headers.Location?.AbsolutePath);
        Assert.Matches("^PP-2027-[0-9]{4}$", plan.PlanNo);
        Assert.Equal(("DRAFT", "Draft", await EmployeeIdAsync()), (plan.Status, plan.StatusLabel, plan.CreatedBy));
        Assert.Equal(
            [(1, table.ItemId, 10m), (2, chair.ItemId, 4m)],
            withLines.Lines.Select(line => (line.LineNo, line.ItemId, line.PlannedQuantity)));
        Assert.Equal(("PIECE", "Piece", 0m, (int?)null), (withLines.Lines[0].UnitCode, withLines.Lines[0].UnitLabel, withLines.Lines[0].AssignedQuantity, withLines.Lines[0].SalesOrderLineId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Plans_created_at_once_get_numbers_in_order()
    {
        // 2031: no other test makes plans for that year.
        var responses = await Http.ParallelAsync(5, _ => production.PostAsJsonAsync("/api/production-plans",
            new PlanRequest("Parallel", new DateOnly(2031, 1, 1), new DateOnly(2031, 1, 31)), Cancel));
        var plans = await Task.WhenAll(responses.Select(response => response.ReadAsync<PlanDetails>()));

        Assert.Equal(["PP-2031-0001", "PP-2031-0002", "PP-2031-0003", "PP-2031-0004", "PP-2031-0005"], plans.Select(plan => plan.PlanNo).Order());
    }

    [Fact]
    public async Task Plan_and_line_dates_must_be_in_order()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var plan = await production.NewPlanAsync();

        var backwardsPlan = await production.PostAsJsonAsync("/api/production-plans", new PlanRequest("Backwards", PlanningData.PeriodEnd, PlanningData.PeriodStart), Cancel);
        var backwardsLine = await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 1, start: new DateOnly(2027, 2, 10), finish: new DateOnly(2027, 2, 1));

        await backwardsPlan.AssertProblemAsync(HttpStatusCode.BadRequest, "invalid_plan_period");
        await backwardsLine.AssertProblemAsync(HttpStatusCode.BadRequest, "invalid_plan_line_dates");
    }

    [Fact]
    public async Task A_plan_dated_before_2000_is_refused()
    {
        var plan = await production.NewPlanAsync();
        var emptyDate = new PlanRequest("Empty date", DateOnly.MinValue, PlanningData.PeriodEnd); // sent as 0001-01-01

        var created = await production.PostAsJsonAsync("/api/production-plans", emptyDate, Cancel);
        var changed = await production.PutAsJsonAsync($"/api/production-plans/{plan.PlanId}", emptyDate, Cancel);

        await created.AssertProblemAsync(HttpStatusCode.BadRequest, "date_too_early");
        await changed.AssertProblemAsync(HttpStatusCode.BadRequest, "date_too_early");
        Assert.Equal(PlanningData.PeriodStart, (await production.GetPlanAsync(plan.PlanId)).PeriodStart);
    }

    [Fact]
    public async Task Whole_items_are_planned_in_whole_numbers()
    {
        var table = await admin.NewItemAsync(consumable: false); // counted in pieces
        var plan = await production.NewPlanAsync();

        var response = await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 2.5m);

        await response.AssertProblemAsync(HttpStatusCode.BadRequest, "fractional_quantity");
    }

    // MFG-1: plan lines are for manufacturable items.

    [Fact]
    [Trait("Rule", "MFG-1")]
    public async Task Plan_line_for_a_non_manufacturable_item()
    {
        var bought = await admin.NewItemAsync(manufacturable: false);
        var plan = await production.NewPlanAsync();

        var response = await production.AddPlanLineAsync(plan.PlanId, bought.ItemId, 1);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "item_not_manufacturable");
        Assert.Empty((await production.GetPlanAsync(plan.PlanId)).Lines);
    }

    // MFG-5: plan lines stay inside the plan period, including when the period changes.

    [Fact]
    [Trait("Rule", "MFG-5")]
    public async Task Plan_line_outside_plan_period()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var plan = await production.NewPlanAsync();

        var startsBefore = await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 1, start: new DateOnly(2026, 12, 31), finish: new DateOnly(2027, 1, 5));
        var endsAfter = await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 1, start: new DateOnly(2027, 3, 30), finish: new DateOnly(2027, 4, 1));

        await startsBefore.AssertProblemAsync(HttpStatusCode.Conflict, "plan_line_outside_period");
        await endsAfter.AssertProblemAsync(HttpStatusCode.Conflict, "plan_line_outside_period");
        Assert.Empty((await production.GetPlanAsync(plan.PlanId)).Lines);
    }

    [Fact]
    [Trait("Rule", "MFG-5")]
    public async Task Plan_period_shrunk_below_its_lines()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var plan = await production.NewPlanAsync();
        await (await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 1)).ReadAsync<PlanDetails>(); // 1 to 10 February

        var shrunk = await production.PutAsJsonAsync($"/api/production-plans/{plan.PlanId}",
            new PlanRequest("Shorter", new DateOnly(2027, 2, 5), PlanningData.PeriodEnd), Cancel);
        var stillFits = await (await production.PutAsJsonAsync($"/api/production-plans/{plan.PlanId}",
            new PlanRequest("February", new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 28)), Cancel)).ReadAsync<PlanDetails>();

        await shrunk.AssertProblemAsync(HttpStatusCode.Conflict, "plan_line_outside_period");
        Assert.Equal(("February", new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 28)), (stillFits.PlanName, stillFits.PeriodStart, stillFits.PeriodEnd));
        await api.AssertConsistentAsync();
    }

    // MFG-6 and MFG-7: a line for a customer order makes the ordered item, for a confirmed order dated on or before its start.

    [Fact]
    [Trait("Rule", "MFG-6")]
    public async Task Plan_line_item_differs_from_sales_order_line_item()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var chair = await admin.NewItemAsync(consumable: false);
        var sale = await api.NewSalesOrderLineAsync(chair.ItemId, 4);
        var plan = await production.NewPlanAsync();

        var response = await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 4, sale);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "plan_line_item_mismatch");
        Assert.Empty(PlannedQuantityCalls(sale));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-7")]
    public async Task Plan_line_for_a_draft_sales_order()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var sale = await api.NewSalesOrderLineAsync(table.ItemId, 4, status: "DRAFT");
        var plan = await production.NewPlanAsync();

        var response = await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 4, sale);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "sales_order_not_confirmed");
        Assert.Empty(PlannedQuantityCalls(sale));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-7")]
    public async Task Plan_line_starts_before_the_order_date()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var sale = await api.NewSalesOrderLineAsync(table.ItemId, 4, orderedOn: new DateOnly(2027, 2, 15));
        var plan = await production.NewPlanAsync();

        var tooEarly = await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 4, sale); // starts 1 February
        var unknown = await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 4, salesOrderLineId: 999_999);

        await tooEarly.AssertProblemAsync(HttpStatusCode.Conflict, "plan_line_before_order");
        await unknown.AssertProblemAsync(HttpStatusCode.BadRequest, "unknown_sales_order_line");
        Assert.Empty(PlannedQuantityCalls(sale));
        await api.AssertConsistentAsync();
    }

    // Only drafts change.

    [Fact]
    public async Task An_approved_plan_cannot_be_changed()
    {
        // Sample data: PP-2026-11 is approved.
        var planId = await api.QueryAsync<int>("SELECT production_plan_id FROM planning.production_plan WHERE plan_no = 'PP-2026-11'");
        var line = await api.QueryAsync<int>("SELECT production_plan_line_id FROM planning.production_plan_line WHERE production_plan_id = $1 AND line_no = 1", planId);
        var table = await admin.NewItemAsync(consumable: false);

        HttpResponseMessage[] responses =
        [
            await production.AddPlanLineAsync(planId, table.ItemId, 1, start: new DateOnly(2026, 11, 1), finish: new DateOnly(2026, 11, 2)),
            await production.PutAsJsonAsync($"/api/production-plans/{planId}/lines/{line}",
                new PlanLineRequest(table.ItemId, null, 1, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 2)), Cancel),
            await production.DeleteAsync($"/api/production-plans/{planId}/lines/{line}", Cancel),
            await production.PutAsJsonAsync($"/api/production-plans/{planId}", new PlanRequest("Renamed", new DateOnly(2026, 10, 1), new DateOnly(2026, 12, 31)), Cancel),
            await production.DeleteAsync($"/api/production-plans/{planId}", Cancel),
        ];

        foreach (var response in responses)
        {
            await response.AssertProblemAsync(HttpStatusCode.Conflict, "plan_not_draft");
        }
        Assert.Equal(6, (await production.GetPlanAsync(planId)).Lines.Count);
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task A_draft_is_deleted_with_its_lines()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var plan = await production.NewPlanAsync();
        await (await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 2)).ReadAsync<PlanDetails>();

        var response = await production.DeleteAsync($"/api/production-plans/{plan.PlanId}", Cancel);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await (await production.GetAsync($"/api/production-plans/{plan.PlanId}", Cancel)).AssertProblemAsync(HttpStatusCode.NotFound, "plan_not_found");
        Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM planning.production_plan_line WHERE production_plan_id = $1", plan.PlanId));
        await api.AssertConsistentAsync();
    }

    [Theory]
    [InlineData(ErpRoles.Sales)]
    [InlineData(ErpRoles.Purchasing)]
    public async Task Only_production_and_admins_write_plans(string role)
    {
        var client = api.LoginAs(role);

        var write = await client.PostAsJsonAsync("/api/production-plans", new PlanRequest("Not mine", PlanningData.PeriodStart, PlanningData.PeriodEnd), Cancel);
        var read = await client.GetAsync("/api/production-plans?status=APPROVED", Cancel);

        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
    }

    /// <summary>The quantities P2M asked Sales to add to the order line's planned quantity, in order.</summary>
    private decimal[] PlannedQuantityCalls(int salesOrderLineId) =>
        [.. api.Services.GetRequiredService<ContractCallLog>()
            .CallsTo<ISalesPlanning>(nameof(ISalesPlanning.AddPlannedQuantityAsync))
            .Where(call => call.Arguments[0] is int line && line == salesOrderLineId)
            .Select(call => (decimal)call.Arguments[1]!)];

    private Task<int> EmployeeIdAsync() =>
        api.QueryAsync<int>("SELECT employee_id FROM core.employee WHERE employee_no = $1", Erp.Core.Accounts.DevelopmentUsers.For(ErpRoles.Production).EmployeeNo);
}
