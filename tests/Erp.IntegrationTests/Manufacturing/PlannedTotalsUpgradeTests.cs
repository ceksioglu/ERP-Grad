using System.Net;
using Erp.IntegrationTests.Infrastructure;
using Erp.Manufacturing.Features.Orders;
using Erp.Manufacturing.Features.Plans;
using Erp.Migrator;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Manufacturing;

/// <summary>
/// Migration 0011 on a database whose totals an older version kept: a completed order took up its plan line at what it
/// was planned for, and a closed plan still covered everything it had planned for a customer. The documents are made
/// through the API; then the two totals are set as the old rules had them, and the real migrator upgrades the database.
/// </summary>
public sealed class PlannedTotalsUpgradeTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const string Migration = "migrations/0011-recalculate-planned-totals.sql";

    private readonly HttpClient production = api.LoginAs(ErpRoles.Production);
    private readonly HttpClient admin = api.LoginAs(ErpRoles.Admin);

    [Fact]
    [Trait("Rule", "MFG-8")]
    [Trait("Rule", "MFG-10")]
    public async Task Migration_0011_recalculates_the_totals_older_versions_kept()
    {
        var partlyMade = await api.ApprovedPlanAsync(admin, production, sold: 10); // makes 3 of the 10 sold, then closes
        await MakeShortAsync(partlyMade);
        var cancelled = await (await production.CreateOrderAsync(partlyMade.LineId, 2)).ReadAsync<ProductionOrderDetails>();
        await (await production.OrderActionAsync(cancelled.ProductionOrderId, "cancel")).ReadAsync<ProductionOrderDetails>();
        await CloseAsync(partlyMade);
        var nothingMade = await api.ApprovedPlanAsync(admin, production, sold: 10); // closes without a production order
        await CloseAsync(nothingMade);
        var stillOpen = await api.ApprovedPlanAsync(admin, production, sold: 10); // 3 made of 4, and another order for 2 to make
        await MakeShortAsync(stillOpen);
        await (await production.CreateOrderAsync(stillOpen.LineId, 2)).ReadAsync<ProductionOrderDetails>();
        await api.AssertConsistentAsync();
        var today = await TotalsAsync();

        await KeepTotalsByTheOldRulesAsync();
        Assert.Equal((4m, 10m), await TotalsOfAsync(partlyMade));
        Assert.Equal((0m, 10m), await TotalsOfAsync(nothingMade));
        Assert.Equal((6m, 10m), await TotalsOfAsync(stillOpen));

        var upgrade = MigrationRunner.Run(api.ConnectionString, seed: true);
        var again = MigrationRunner.Run(api.ConnectionString, seed: true);

        Assert.True(upgrade.Successful, upgrade.Error?.Message);
        Assert.Equal([Migration], upgrade.Scripts.Select(script => script.Name));
        Assert.Empty(again.Scripts);
        Assert.Equal((3m, 3m), await TotalsOfAsync(partlyMade)); // the cancelled order counts for nothing
        Assert.Equal((0m, 0m), await TotalsOfAsync(nothingMade));
        Assert.Equal((5m, 10m), await TotalsOfAsync(stillOpen)); // 3 made + 2 to make; an open plan still covers the whole sale
        Assert.Equal(today, await TotalsAsync()); // every other line, the sample data's included, is as it was
        await api.AssertConsistentAsync();

        // What was given back can be used again: another plan for the 7 tables not made, and an order for the 5 left.
        var next = await production.NewPlanAsync();
        await (await production.AddPlanLineAsync(next.PlanId, partlyMade.Table.ItemId, 7, partlyMade.SalesOrderLineId)).ReadAsync<PlanDetails>();
        Assert.Equal(HttpStatusCode.Created, (await production.CreateOrderAsync(stillOpen.LineId, 5)).StatusCode);
        await api.AssertConsistentAsync();
    }

    /// <summary>An order for 4 of the plan line's 10 tables that completes with 3.</summary>
    private async Task MakeShortAsync(ProductionData.Factory factory)
    {
        var started = new DateOnly(2026, 12, 1);
        var order = await production.StartedOrderAsync(factory, 4, started);
        await production.ReceiveAsync(order.ProductionOrderId, 3, started.AddDays(2));
        await (await production.OrderActionAsync(order.ProductionOrderId, "complete", started.AddDays(3))).ReadAsync<ProductionOrderDetails>();
    }

    private async Task CloseAsync(ProductionData.Factory factory) =>
        await (await production.PostWithKeyAsync($"/api/production-plans/{factory.PlanId}/close", new { })).ReadAsync<PlanDetails>();

    /// <summary>Both totals as versions before 0011 kept them, and 0011 not run yet. It changes no table, so nothing else differs.</summary>
    private async Task KeepTotalsByTheOldRulesAsync()
    {
        await api.ExecuteAsync(
            """
            UPDATE planning.production_plan_line l SET assigned_quantity =
                (SELECT COALESCE(SUM(planned_quantity), 0) FROM production.production_order
                 WHERE production_plan_line_id = l.production_plan_line_id AND status <> 'CANCELLED')
            """);
        await api.ExecuteAsync(
            """
            UPDATE sales.sales_order_line s SET planned_quantity =
                (SELECT COALESCE(SUM(planned_quantity), 0) FROM planning.production_plan_line WHERE sales_order_line_id = s.order_line_id)
            """);
        await api.ExecuteAsync("DELETE FROM public.schema_versions WHERE scriptname = $1", Migration);
    }

    /// <summary>What production orders take of the factory's plan line, and what plans cover of its customer order line.</summary>
    private async Task<(decimal Assigned, decimal Planned)> TotalsOfAsync(ProductionData.Factory factory) =>
        (await api.QueryAsync<decimal>("SELECT assigned_quantity FROM planning.production_plan_line WHERE production_plan_line_id = $1", factory.LineId),
         await api.PlannedForSaleAsync(factory.SalesOrderLineId!.Value));

    /// <summary>Both totals of every line in the database, as text.</summary>
    private Task<string> TotalsAsync() => api.QueryAsync<string>(
        """
        SELECT concat_ws(' / ',
            (SELECT string_agg(production_plan_line_id || ':' || assigned_quantity, ', ' ORDER BY production_plan_line_id) FROM planning.production_plan_line),
            (SELECT string_agg(order_line_id || ':' || planned_quantity, ', ' ORDER BY order_line_id) FROM sales.sales_order_line))
        """);
}
