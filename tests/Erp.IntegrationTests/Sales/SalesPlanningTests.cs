using System.Net;
using System.Net.Http.Json;
using Erp.IntegrationTests.Infrastructure;
using Erp.Sales.Features.Orders;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Sales;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.IntegrationTests.Sales;

public sealed class SalesPlanningTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const string Orders = "/api/sales-orders";
    private const string Plans = "/test/sales-planning";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact, Trait("Rule", "MFG-8")]
    public async Task Signed_deltas_and_bounds_are_enforced_and_failures_roll_back_the_callers_command()
    {
        using var production = api.LoginAs(ErpRoles.Production);
        var line = await ConfirmOrderLineAsync(10m);
        using var added = await production.PostAsJsonAsync(Plans, new ApplyPlannedQuantity(line, 6m), Ct);
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        Assert.Equal(6m, await PlannedAsync(line));

        using var subtract = await production.PostAsJsonAsync(Plans, new ApplyPlannedQuantity(line, -2m), Ct);
        Assert.Equal(HttpStatusCode.OK, subtract.StatusCode);
        Assert.Equal(4m, await PlannedAsync(line));

        using var exceeds = await production.PostWithKeyAsync(Plans, new ApplyPlannedQuantity(line, 5m, 2m), language: "tr-TR");
        var error = await exceeds.AssertProblemAsync(HttpStatusCode.Conflict, "planned_within_ordered");
        Assert.Contains("Planlanan miktar", error.GetProperty("title").GetString()!);
        Assert.Equal(4m, await PlannedAsync(line)); // The first, otherwise successful adjustment rolled back too.

        using var negative = await production.PostAsJsonAsync(Plans, new ApplyPlannedQuantity(line, -5m), Ct);
        await negative.AssertProblemAsync(HttpStatusCode.Conflict, "planned_within_ordered");

        using var rounding = await production.PostAsJsonAsync(Plans, new ApplyPlannedQuantity(line, 0.0001m), Ct);
        await rounding.AssertProblemAsync(HttpStatusCode.BadRequest, "sales_planned_quantity_invalid_precision");
        Assert.Equal(4m, await PlannedAsync(line));

        using var missing = await production.PostAsJsonAsync(Plans, new ApplyPlannedQuantity(int.MaxValue, 1m), Ct);
        await missing.AssertProblemAsync(HttpStatusCode.NotFound, "sales_order_line_not_found");

        using var zero = await production.PostAsJsonAsync(Plans, new ApplyPlannedQuantity(line, -4m), Ct);
        Assert.Equal(HttpStatusCode.OK, zero.StatusCode);
        Assert.Equal(0m, await PlannedAsync(line));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "MFG-8")]
    public async Task Simultaneous_production_commands_cannot_plan_more_than_the_ordered_quantity()
    {
        using var production = api.LoginAs(ErpRoles.Production);
        var line = await ConfirmOrderLineAsync(5m);
        var attempts = await Http.ParallelAsync(20, _ =>
            production.PostAsJsonAsync(Plans, new ApplyPlannedQuantity(line, 1m), Ct));
        try
        {
            Assert.Equal(5, attempts.Count(response => response.StatusCode == HttpStatusCode.OK));
            var failures = attempts.Where(response => response.StatusCode != HttpStatusCode.OK).ToArray();
            Assert.Equal(15, failures.Length);
            foreach (var response in failures)
                await response.AssertProblemAsync(HttpStatusCode.Conflict, "planned_within_ordered");
            Assert.Equal(5m, await PlannedAsync(line));
        }
        finally
        {
            foreach (var response in attempts)
                response.Dispose();
        }

        // The test caller does not create real P2M rows; release its synthetic demand before checking totals.
        using var release = await production.PostAsJsonAsync(Plans, new ApplyPlannedQuantity(line, -5m), Ct);
        Assert.Equal(HttpStatusCode.OK, release.StatusCode);
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "MFG-8")]
    public async Task Replaying_the_callers_command_does_not_apply_the_delta_twice()
    {
        using var production = api.LoginAs(ErpRoles.Production);
        var line = await ConfirmOrderLineAsync(10m);
        var key = Guid.NewGuid();
        var command = new ApplyPlannedQuantity(line, 3m);
        using var first = await production.PostWithKeyAsync(Plans, command, key);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var replay = await production.PostWithKeyAsync(Plans, command, key);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues(IdempotencyKey.ReplayedHeaderName)));
        using var mismatch = await production.PostWithKeyAsync(Plans, command with { Delta = 4m }, key);
        await mismatch.AssertProblemAsync(HttpStatusCode.Conflict, "idempotency_key_conflict");
        Assert.Equal(3m, await PlannedAsync(line));

        // No persisted plan is created by the integration-only caller.
        using var release = await production.PostAsJsonAsync(Plans, new ApplyPlannedQuantity(line, -3m), Ct);
        Assert.Equal(HttpStatusCode.OK, release.StatusCode);
        await api.AssertConsistentAsync();
    }

    private Task<decimal> PlannedAsync(int lineId) =>
        api.QueryAsync<decimal>("SELECT planned_quantity FROM sales.sales_order_line WHERE order_line_id=$1", lineId);

    private async Task<int> ConfirmOrderLineAsync(decimal quantity)
    {
        using var sales = api.LoginAs(ErpRoles.Sales);
        var customer = await api.QueryAsync<int>("SELECT customer_id FROM core.customer WHERE is_active ORDER BY customer_id LIMIT 1");
        var item = await api.QueryAsync<int>("SELECT item_id FROM core.item WHERE is_active AND is_sellable AND unit_code='PIECE' ORDER BY item_id LIMIT 1");
        var request = new NewOrder(("MFG8-" + Guid.NewGuid().ToString("N"))[..24], customer, new(2026, 12, 7), "TRY");
        using var created = await sales.PostAsJsonAsync(Orders, request, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var order = await created.ReadAsync<OrderHeader>();
        using var added = await sales.PostAsJsonAsync($"{Orders}/{order.OrderId}/lines",
            new OrderLineInput(item, quantity, 50m, 20m), Ct);
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        using var confirmed = await sales.PostWithKeyAsync($"{Orders}/{order.OrderId}/confirmation", new { });
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        return (await added.ReadAsync<OrderLineView>()).OrderLineId;
    }
}

// Integration-only stand-in for the future Manufacturing caller. Not an ERP endpoint.
[ApiController]
[Route("test/sales-planning")]
public sealed class SalesPlanningTestController(ICommandRunner commands) : ControllerBase
{
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    [HttpPost]
    public Task<int> Apply(ApplyPlannedQuantity request, CancellationToken ct) =>
        commands.ExecuteAsync(request, ct);
}

public sealed record ApplyPlannedQuantity(int OrderLineId, decimal Delta, decimal? SecondDelta = null) : ICommand<int>;

internal sealed class ApplyPlannedQuantityHandler(ISalesPlanning planning) : ICommandHandler<ApplyPlannedQuantity, int>
{
    public async Task<int> HandleAsync(ApplyPlannedQuantity command, CancellationToken ct)
    {
        await planning.AddPlannedQuantityAsync(command.OrderLineId, command.Delta, ct);
        if (command.SecondDelta is decimal second)
            await planning.AddPlannedQuantityAsync(command.OrderLineId, second, ct);
        return command.OrderLineId;
    }
}
