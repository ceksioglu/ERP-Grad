using System.Net;
using System.Net.Http.Json;
using Erp.Core.Features.Items;
using Erp.IntegrationTests.Infrastructure;
using Erp.Inventory.Features.Stock;
using Erp.Manufacturing.Features.Orders;
using Erp.Manufacturing.Features.Plans;
using Erp.Purchasing.Features.Orders;
using Erp.Purchasing.Features.Requisitions;
using Erp.Shared.Contracts.Purchasing;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Npgsql;

namespace Erp.IntegrationTests.Manufacturing;

/// <summary>
/// Approving a plan: requirements through every BOM level, sub-assembly lines, the stock snapshot and the purchase
/// requisition for shortages (MFG-5, MFG-23); the draft's preview; closing. They check the requisitions Purchasing saves
/// for the plan.
/// </summary>
public sealed class PlanApprovalTests(ErpApi api) : IClassFixture<ErpApi>
{
    private static readonly DateOnly January = new(2027, 1, 1);

    private readonly HttpClient production = api.LoginAs(ErpRoles.Production);
    private readonly HttpClient admin = api.LoginAs(ErpRoles.Admin);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>
    /// A table made of 4 legs (3% scrap) and half a pack of screws; legs are made, 3 days each, of 0.06 m3 of wood (8%
    /// scrap). Every BOM and routing is approved from January 2027. In stock: 15 legs, 0.5 m3 of wood, 1 pack of screws.
    /// </summary>
    private async Task<(ItemDetails Table, ItemDetails Legs, ItemDetails Wood, ItemDetails Screws)> FactoryAsync(bool legsCanBeBought = false)
    {
        var table = await admin.NewItemAsync(consumable: false);
        var legs = await admin.NewItemAsync(leadTimeDays: 3, purchasable: legsCanBeBought);
        var wood = await admin.NewItemAsync(manufacturable: false, purchasable: true, unit: "M3");
        var screws = await admin.NewItemAsync(manufacturable: false, purchasable: true, unit: "PACK");
        await ApprovedBomAsync(table.ItemId, (legs.ItemId, 4m, 3m), (screws.ItemId, 0.5m, 0m));
        await ApprovedBomAsync(legs.ItemId, (wood.ItemId, 0.06m, 8m));
        await RoutedAsync(table.ItemId);
        await RoutedAsync(legs.ItemId);
        await CountAsync(legs.ItemId, 15);
        await CountAsync(wood.ItemId, 0.5m);
        await CountAsync(screws.ItemId, 1);
        return (table, legs, wood, screws);
    }

    [Fact]
    public async Task Approval_makes_the_short_legs_saves_requirements_and_stock_and_matches_the_preview()
    {
        var (table, legs, wood, screws) = await FactoryAsync();
        var plan = await production.NewPlanAsync();
        await (await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 10, start: new DateOnly(2027, 2, 10), finish: new DateOnly(2027, 2, 20)))
            .ReadAsync<PlanDetails>();

        var preview = await RequirementsAsync(plan.PlanId);
        var approved = await (await ApproveAsync(plan.PlanId)).ReadAsync<PlanDetails>();
        var saved = await RequirementsAsync(plan.PlanId);

        // Legs: 10 x 4 x 1.03 = 41.2, so 42 whole ones needed, 15 in stock: make 27, finishing the day before the tables
        // start and starting 3 days earlier. Wood: 27 x 0.06 x 1.08 = 1.7496, so 1.750 for the legs, 0.5 in stock: buy 1.250.
        // Screws: 10 x 0.5 = 5 packs, 1 in stock: buy 4.
        Assert.True(preview.IsPreview);
        Assert.Equal([(legs.ItemId, 27m, new DateOnly(2027, 2, 6), new DateOnly(2027, 2, 9))],
            preview.LinesToAdd.Select(line => (line.ItemId, line.PlannedQuantity, line.PlannedStartDate, line.PlannedFinishDate)));
        var expected = new Dictionary<int, (decimal, decimal, decimal, decimal, DateOnly)>
        {
            [legs.ItemId] = (42m, 15m, 27m, 0m, new DateOnly(2027, 2, 10)),
            [screws.ItemId] = (5m, 1m, 0m, 4m, new DateOnly(2027, 2, 10)),
            [wood.ItemId] = (1.75m, 0.5m, 0m, 1.25m, new DateOnly(2027, 2, 6)),
        };
        Assert.Equal(expected, Components(preview));
        Assert.Equal(("APPROVED", "Approved", await EmployeeIdAsync()), (approved.Status, approved.StatusLabel, approved.ApprovedBy));
        Assert.Equal([(1, table.ItemId, 10m), (2, legs.ItemId, 27m)], approved.Lines.Select(line => (line.LineNo, line.ItemId, line.PlannedQuantity)));
        Assert.False(saved.IsPreview);
        Assert.Empty(saved.LinesToAdd);
        Assert.Equal(expected, Components(saved));
        Assert.Equal(3L, await api.QueryAsync<long>("SELECT count(*) FROM planning.plan_stock_snapshot WHERE production_plan_id = $1", plan.PlanId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-23")]
    public async Task Shortages_become_one_purchase_requisition_linked_to_the_plan()
    {
        var (table, _, wood, screws) = await FactoryAsync();
        var plan = await production.NewPlanAsync();
        await (await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 10, start: new DateOnly(2027, 2, 10), finish: new DateOnly(2027, 2, 20)))
            .ReadAsync<PlanDetails>();

        await (await ApproveAsync(plan.PlanId)).ReadAsync<PlanDetails>();

        var call = Assert.Single(await RequisitionsAsync(plan.PlanId));
        Assert.Equal(
            new Dictionary<int, decimal> { [wood.ItemId] = 1.25m, [screws.ItemId] = 4m },
            call.Lines.ToDictionary(line => line.ItemId, line => line.Quantity));
        Assert.Equal(new DateOnly(2027, 2, 6), call.RequiredBy); // when the wood is first needed
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-23")]
    public async Task Nothing_is_bought_when_stock_covers_the_plan()
    {
        var (table, _, _, _) = await FactoryAsync();
        var plan = await production.NewPlanAsync();
        await (await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 2)).ReadAsync<PlanDetails>(); // 9 legs, 1 pack of screws

        var approved = await (await ApproveAsync(plan.PlanId)).ReadAsync<PlanDetails>();

        Assert.Single(approved.Lines); // 15 legs in stock: none to make
        Assert.Empty(await RequisitionsAsync(plan.PlanId));
        await api.AssertConsistentAsync();
    }

    // P-4, "Stock used for planning": stock on hand less what other approved plans and their unfinished orders still need.

    [Fact]
    [Trait("Rule", "MFG-23")]
    public async Task Two_approved_plans_share_the_stock_instead_of_each_counting_all_of_it()
    {
        var (table, legs, wood, screws) = await FactoryAsync(); // 15 legs, 0.5 m3 of wood, 1 pack of screws
        var first = await PlanForTablesAsync(table.ItemId, 2); // 8.24 legs, so 9, and 1 pack: stock covers it
        await (await ApproveAsync(first.PlanId)).ReadAsync<PlanDetails>();
        var second = await PlanForTablesAsync(table.ItemId, 2);

        var preview = await RequirementsAsync(second.PlanId);
        var approved = await (await ApproveAsync(second.PlanId)).ReadAsync<PlanDetails>();
        var saved = await RequirementsAsync(second.PlanId);

        // Legs: 15 on hand, 9 claimed by the first plan: 6 left for the 9 needed, so make 3. Screws: the first plan claims
        // the only pack, so buy 1. Wood: the first plan makes no legs, so the 0.5 m3 covers the 0.195 for 3 legs.
        var expected = new Dictionary<int, (decimal, decimal, decimal)>
        {
            [legs.ItemId] = (15m, 9m, 0m),
            [screws.ItemId] = (1m, 1m, 1m),
            [wood.ItemId] = (0.5m, 0m, 0m),
        };
        Assert.Equal(expected, Stock(preview));
        Assert.Equal(expected, Stock(saved));
        Assert.Equal([(table.ItemId, 2m), (legs.ItemId, 3m)], approved.Lines.Select(line => (line.ItemId, line.PlannedQuantity)));
        Assert.Equal(
            new Dictionary<int, decimal> { [screws.ItemId] = 1m },
            Assert.Single(await RequisitionsAsync(second.PlanId)).Lines.ToDictionary(line => line.ItemId, line => line.Quantity));
        Assert.Equal(1L, await api.QueryAsync<long>(
            "SELECT count(*) FROM planning.plan_stock_snapshot WHERE production_plan_id = $1 AND item_id = $2 AND claimed_quantity = 9", second.PlanId, legs.ItemId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-23")]
    public async Task A_plan_that_makes_some_of_what_it_needs_claims_only_the_rest()
    {
        var (table, legs, wood, _) = await FactoryAsync();
        var first = await PlanForTablesAsync(table.ItemId, 10); // 42 legs: 15 from stock, 27 made
        await (await ApproveAsync(first.PlanId)).ReadAsync<PlanDetails>();
        var second = await PlanForTablesAsync(table.ItemId, 2);

        var preview = await RequirementsAsync(second.PlanId);

        // The first plan claims 42 - 27 = 15 legs, leaving none for the 9 needed: make 9. It claims all the wood its 27
        // legs need (1.750), so the 9 legs' 0.5832 is bought, rounded up.
        Assert.Equal([(legs.ItemId, 9m)], preview.LinesToAdd.Select(line => (line.ItemId, line.PlannedQuantity)));
        Assert.Equal((15m, 15m, 0m), Stock(preview)[legs.ItemId]);
        Assert.Equal((0.5m, 1.75m, 0.584m), Stock(preview)[wood.ItemId]);
    }

    [Theory]
    [InlineData(false)] // the customer's legs are only planned
    [InlineData(true)] // or already on an unfinished production order
    [Trait("Rule", "MFG-23")]
    public async Task What_a_plan_makes_for_a_customer_does_not_lower_its_claim(bool ordered)
    {
        var (table, legs, _, _) = await FactoryAsync();
        var first = await PlanForTablesAsync(table.ItemId, 2); // 9 legs, from the 15 in stock
        var customer = await api.NewSalesOrderLineAsync(legs.ItemId, 8);
        await (await production.AddPlanLineAsync(first.PlanId, legs.ItemId, 8, customer)).ReadAsync<PlanDetails>();
        var approved = await (await ApproveAsync(first.PlanId)).ReadAsync<PlanDetails>();
        var customerLine = Assert.Single(approved.Lines, line => line.SalesOrderLineId == customer);
        if (ordered)
        {
            await (await production.CreateOrderAsync(customerLine.PlanLineId, 8)).ReadAsync<ProductionOrderDetails>();
        }
        var second = await PlanForTablesAsync(table.ItemId, 2);

        var preview = await RequirementsAsync(second.PlanId);

        // The 8 legs being made go to the customer, so the first plan still claims all 9 it needs: 6 are left, make 3.
        Assert.Equal((15m, 9m, 0m), Stock(preview)[legs.ItemId]);
        Assert.Equal([(legs.ItemId, 3m)], preview.LinesToAdd.Select(line => (line.ItemId, line.PlannedQuantity)));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-23")]
    public async Task An_order_takes_over_its_lines_claim_until_its_material_is_issued()
    {
        var (table, legs, _, screws) = await FactoryAsync();
        var first = await PlanForTablesAsync(table.ItemId, 2);
        var line = (await (await ApproveAsync(first.PlanId)).ReadAsync<PlanDetails>()).Lines.Single();
        var second = await PlanForTablesAsync(table.ItemId, 2);

        var order = await (await production.CreateOrderAsync(line.PlanLineId, 2)).ReadAsync<ProductionOrderDetails>();
        var ordered = Stock(await RequirementsAsync(second.PlanId));
        await (await production.OrderActionAsync(order.ProductionOrderId, "release")).ReadAsync<object>();
        await (await production.OrderActionAsync(order.ProductionOrderId, "start")).ReadAsync<object>();
        var today = DateOnly.FromDateTime(DateTime.Now);
        await production.IssueAsync(order.ProductionOrderId, legs.ItemId, 9, today);
        await production.IssueAsync(order.ProductionOrderId, screws.ItemId, 1, today);
        var issued = Stock(await RequirementsAsync(second.PlanId));

        // The order needs 9 whole legs (8.24 rounded up) and 1 pack: claimed until issued, then gone from stock instead.
        Assert.Equal(((15m, 9m, 0m), (1m, 1m, 1m)), (ordered[legs.ItemId], ordered[screws.ItemId]));
        Assert.Equal(((6m, 0m, 0m), (0m, 0m, 1m)), (issued[legs.ItemId], issued[screws.ItemId]));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-23")]
    public async Task A_closed_plan_claims_nothing()
    {
        var (table, legs, _, _) = await FactoryAsync();
        var first = await PlanForTablesAsync(table.ItemId, 2);
        await (await ApproveAsync(first.PlanId)).ReadAsync<PlanDetails>();
        var second = await PlanForTablesAsync(table.ItemId, 2);
        var before = Stock(await RequirementsAsync(second.PlanId));

        await (await CloseAsync(first.PlanId)).ReadAsync<PlanDetails>();
        var after = Stock(await RequirementsAsync(second.PlanId));

        Assert.Equal((15m, 9m, 0m), before[legs.ItemId]);
        Assert.Equal((15m, 0m, 0m), after[legs.ItemId]);
    }

    /// <summary>
    /// The plan buys what its orders will need, however they split its line: one of 20 tables, or two of 10 that would each
    /// round 10.5 panels up to 11.
    /// </summary>
    [Theory]
    [InlineData("PIECE", 1, 5, 21, new[] { 20 }, new[] { 21.0 })]
    [InlineData("PIECE", 1, 5, 21, new[] { 10, 10 }, new[] { 11.0, 10.0 })]
    [InlineData("PIECE", 0.3, 0, 6, new[] { 7, 7, 6 }, new[] { 3.0, 2.0, 1.0 })]
    [InlineData("M3", 0.0043, 8, 0.093, new[] { 20 }, new[] { 0.093 })] // 0.09288
    [InlineData("M3", 0.0043, 8, 0.093, new[] { 15, 5 }, new[] { 0.070, 0.023 })] // 0.06966 and 0.02322
    [Trait("Rule", "MFG-23")]
    [Trait("Rule", "MFG-15")]
    public async Task A_plan_buys_what_its_production_orders_need(string unit, double per, double scrap, double bought, int[] orders, double[] required)
    {
        var table = await admin.NewItemAsync(consumable: false);
        var panel = await admin.NewItemAsync(manufacturable: false, purchasable: true, unit: unit);
        await ApprovedBomAsync(table.ItemId, (panel.ItemId, (decimal)per, (decimal)scrap));
        await RoutedAsync(table.ItemId);
        var plan = await PlanForTablesAsync(table.ItemId, 20);
        await (await ApproveAsync(plan.PlanId)).ReadAsync<PlanDetails>();

        var made = new List<decimal>();
        foreach (var quantity in orders)
        {
            made.Add((await (await production.CreateOrderAsync(plan.Lines[0].PlanLineId, quantity)).ReadAsync<ProductionOrderDetails>()).Components.Single().RequiredQuantity);
        }

        Assert.Equal((decimal)bought, Assert.Single(Assert.Single(await RequisitionsAsync(plan.PlanId)).Lines).Quantity);
        Assert.Equal(required.Select(quantity => (decimal)quantity), made);
        await api.AssertConsistentAsync();
    }

    /// <summary>
    /// The extra compares the orders made so far with one order for what they make. It isn't a shortage yet: at 0.3 panels a
    /// table, two orders for one table require one panel more, and an order for the other five then takes only one.
    /// </summary>
    [Fact]
    [Trait("Rule", "MFG-15")]
    public async Task A_later_order_can_make_up_what_small_ones_require_beyond_the_plan()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var panel = await admin.NewItemAsync(manufacturable: false, purchasable: true);
        await ApprovedBomAsync(table.ItemId, (panel.ItemId, 0.3m, 0m));
        await RoutedAsync(table.ItemId);
        var plan = await PlanForTablesAsync(table.ItemId, 7);
        await (await ApproveAsync(plan.PlanId)).ReadAsync<PlanDetails>();

        var panels = new List<OrderComponentDetails>();
        foreach (var size in new[] { 1, 1, 5 })
        {
            panels.Add((await (await production.CreateOrderAsync(plan.Lines[0].PlanLineId, size)).ReadAsync<ProductionOrderDetails>()).Components.Single());
        }

        Assert.Equal([1m, 1m, 1m], panels.Select(one => one.RequiredQuantity)); // 3 for 7 tables, as the plan
        Assert.Equal([0m, 1m, 0m], panels.Select(one => one.SplitExtraQuantity));
    }

    /// <summary>Where the unit has fractions, an order takes at least 0.001 of it, so tiny needs add up the same way.</summary>
    [Fact]
    [Trait("Rule", "MFG-15")]
    public async Task Small_orders_of_a_material_with_fractions_add_up_from_a_thousandth()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var glue = await admin.NewItemAsync(manufacturable: false, purchasable: true, unit: "M3");
        await ApprovedBomAsync(table.ItemId, (glue.ItemId, 0.0003m, 0m));
        await RoutedAsync(table.ItemId);
        var plan = await PlanForTablesAsync(table.ItemId, 5);
        await (await ApproveAsync(plan.PlanId)).ReadAsync<PlanDetails>();

        var orders = new List<OrderComponentDetails>();
        for (var made = 0; made < 5; made++)
        {
            orders.Add((await (await production.CreateOrderAsync(plan.Lines[0].PlanLineId, 1)).ReadAsync<ProductionOrderDetails>()).Components.Single());
        }

        Assert.All(orders, one => Assert.Equal(0.001m, one.RequiredQuantity)); // 0.005, where one order for 5 takes 0.002
        Assert.Equal(0.003m, orders[^1].SplitExtraQuantity);
    }

    /// <summary>
    /// An order takes at least one unit, so orders that each need less add up to more than the plan bought. Every open order
    /// of the line says how much; cancelling one takes its part away.
    /// </summary>
    [Theory]
    [InlineData(0.3, 5, 6, 0)]
    [InlineData(0.3, 2, 10, 4)]
    [InlineData(0.3, 1, 20, 14)]
    [InlineData(1.05, 1, 21, 0)]
    [Trait("Rule", "MFG-15")]
    public async Task Orders_too_small_for_one_unit_say_what_they_require_beyond_one_order(double per, int size, int required, int extra)
    {
        var table = await admin.NewItemAsync(consumable: false);
        var panel = await admin.NewItemAsync(manufacturable: false, purchasable: true);
        await ApprovedBomAsync(table.ItemId, (panel.ItemId, (decimal)per, 0m));
        await RoutedAsync(table.ItemId);
        var plan = await PlanForTablesAsync(table.ItemId, 20);
        await (await ApproveAsync(plan.PlanId)).ReadAsync<PlanDetails>();
        async Task<OrderComponentDetails> PanelOfAsync(int orderId) =>
            (await (await production.GetAsync($"/api/production-orders/{orderId}", Cancel)).ReadAsync<ProductionOrderDetails>()).Components.Single();

        var orders = new List<ProductionOrderDetails>();
        for (var made = 0; made < 20; made += size)
        {
            orders.Add(await (await production.CreateOrderAsync(plan.Lines[0].PlanLineId, size)).ReadAsync<ProductionOrderDetails>());
        }

        Assert.Equal(0m, orders[0].Components.Single().SplitExtraQuantity); // alone on its line
        Assert.Equal(required, orders.Sum(order => order.Components.Single().RequiredQuantity));
        Assert.Equal(extra, orders[^1].Components.Single().SplitExtraQuantity);
        Assert.Equal(extra, (await PanelOfAsync(orders[0].ProductionOrderId)).SplitExtraQuantity);
        if (extra > 0)
        {
            var cancelled = await (await production.OrderActionAsync(orders[^1].ProductionOrderId, "cancel")).ReadAsync<ProductionOrderDetails>();
            Assert.Equal(0m, cancelled.Components.Single().SplitExtraQuantity);
            // The others still need 6 for 18 or 19 tables, and require one less.
            Assert.Equal(extra - 1, (await PanelOfAsync(orders[0].ProductionOrderId)).SplitExtraQuantity);
        }
    }

    [Fact]
    [Trait("Rule", "MFG-15")]
    public async Task A_cancelled_orders_material_goes_to_the_next_order_of_its_line()
    {
        var (_, line) = await TwentyTablesAsync();
        async Task<ProductionOrderDetails> OrderTenAsync() =>
            await (await production.CreateOrderAsync(line, 10)).ReadAsync<ProductionOrderDetails>();

        var first = await OrderTenAsync();
        var second = await OrderTenAsync();
        await (await production.OrderActionAsync(first.ProductionOrderId, "cancel")).ReadAsync<ProductionOrderDetails>();
        var third = await OrderTenAsync();

        Assert.Equal((11m, 10m, 11m), (first.Components[0].RequiredQuantity, second.Components[0].RequiredQuantity, third.Components[0].RequiredQuantity));
    }

    [Fact]
    [Trait("Rule", "MFG-15")]
    public async Task An_order_completed_short_counts_at_what_it_received_for_the_next_orders_material()
    {
        var (panel, line) = await TwentyTablesAsync(); // 1.05 panels each: the plan buys 21
        var day = new DateOnly(2026, 12, 1);
        await production.CountAsync(1, panel, 21, new DateOnly(2026, 10, 1));
        var first = await (await production.CreateOrderAsync(line, 10)).ReadAsync<ProductionOrderDetails>();
        await (await production.OrderActionAsync(first.ProductionOrderId, "release")).ReadAsync<object>();
        await (await production.OrderActionAsync(first.ProductionOrderId, "start", day)).ReadAsync<object>();
        await production.IssueAsync(first.ProductionOrderId, panel, 7, day);
        await production.ReceiveAsync(first.ProductionOrderId, 6, day);
        await (await production.OrderActionAsync(first.ProductionOrderId, "complete", day)).ReadAsync<object>();

        var rest = await (await production.CreateOrderAsync(line, 14)).ReadAsync<ProductionOrderDetails>();

        Assert.Equal(14m, rest.Components[0].RequiredQuantity); // 21 less the 7 that 6 tables take
    }

    [Fact]
    public async Task Legs_the_plan_makes_count_only_if_they_are_finished_before_they_are_needed()
    {
        var (table, legs, _, _) = await FactoryAsync();
        // The tables start on 1 February and need 42 legs; 15 are in stock. 27 more are ready on 20 February, or on 31 January.
        var late = await production.NewPlanAsync();
        await (await production.AddPlanLineAsync(late.PlanId, table.ItemId, 10)).ReadAsync<PlanDetails>();
        await (await production.AddPlanLineAsync(late.PlanId, legs.ItemId, 27, start: new DateOnly(2027, 2, 10), finish: new DateOnly(2027, 2, 20)))
            .ReadAsync<PlanDetails>();
        var inTime = await production.NewPlanAsync();
        await (await production.AddPlanLineAsync(inTime.PlanId, table.ItemId, 10)).ReadAsync<PlanDetails>();
        await (await production.AddPlanLineAsync(inTime.PlanId, legs.ItemId, 27, start: new DateOnly(2027, 1, 20), finish: new DateOnly(2027, 1, 31)))
            .ReadAsync<PlanDetails>();

        var preview = await RequirementsAsync(late.PlanId);
        var approved = await (await ApproveAsync(late.PlanId)).ReadAsync<PlanDetails>();
        var saved = await RequirementsAsync(late.PlanId);
        var covered = await (await ApproveAsync(inTime.PlanId)).ReadAsync<PlanDetails>();

        // 27 are missing on 1 February: another 27, finished the day before. The late line stays as planned.
        Assert.Equal([(legs.ItemId, 27m, new DateOnly(2027, 1, 28), new DateOnly(2027, 1, 31))],
            preview.LinesToAdd.Select(line => (line.ItemId, line.PlannedQuantity, line.PlannedStartDate, line.PlannedFinishDate)));
        Assert.Equal([(table.ItemId, 10m), (legs.ItemId, 27m), (legs.ItemId, 27m)], approved.Lines.Select(line => (line.ItemId, line.PlannedQuantity)));
        Assert.Equal((42m, 15m, 54m, 0m, new DateOnly(2027, 2, 1)), Components(preview)[legs.ItemId]);
        Assert.Equal(Components(preview), Components(saved));
        Assert.Equal(2, covered.Lines.Count); // nothing to add
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-5")]
    [Trait("Rule", "MFG-23")]
    public async Task Short_parts_are_made_and_bought_for_the_first_day_they_are_short()
    {
        var (table, legs, wood, screws) = await FactoryAsync();
        var plan = await production.NewPlanAsync(); // from 1 January
        // One table on 2 January and ten on 1 February need 5 and 42 legs (4.12 and 41.2). The 15 in stock cover the first.
        await (await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 1, start: new DateOnly(2027, 1, 2), finish: new DateOnly(2027, 1, 5))).ReadAsync<PlanDetails>();
        await (await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 10)).ReadAsync<PlanDetails>();

        var preview = await RequirementsAsync(plan.PlanId);
        var approved = await (await ApproveAsync(plan.PlanId)).ReadAsync<PlanDetails>();
        var call = Assert.Single(await RequisitionsAsync(plan.PlanId));

        // 47 less 15 is 32 short on 1 February: 32 legs, finished the day before, not before 2 January.
        Assert.Equal([(legs.ItemId, 32m, new DateOnly(2027, 1, 28), new DateOnly(2027, 1, 31))],
            preview.LinesToAdd.Select(line => (line.ItemId, line.PlannedQuantity, line.PlannedStartDate, line.PlannedFinishDate)));
        Assert.Equal((legs.ItemId, 32m, new DateOnly(2027, 1, 28)), approved.Lines[2] is var line ? (line.ItemId, line.PlannedQuantity, line.PlannedStartDate) : default);
        Assert.Equal((47m, 15m, 32m, 0m, new DateOnly(2027, 1, 2)), Components(preview)[legs.ItemId]); // still first needed on 2 January
        // Wood: 32 x 0.06 x 1.08 = 2.0736 for the legs on 28 January, 0.5 in stock. Screws: 1 and 5 packs, 1 in stock, short from 1 February.
        Assert.Equal(
            new Dictionary<int, decimal> { [wood.ItemId] = 1.574m, [screws.ItemId] = 5m },
            call.Lines.ToDictionary(shortage => shortage.ItemId, shortage => shortage.Quantity));
        Assert.Equal(new DateOnly(2027, 1, 28), call.RequiredBy);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-23")]
    public async Task A_part_the_plan_makes_too_late_is_bought_and_the_saved_requirements_say_so()
    {
        var chair = await admin.NewItemAsync(consumable: false);
        var seat = await admin.NewItemAsync(purchasable: true); // made from March on, bought until then
        var fabric = await admin.NewItemAsync(manufacturable: false);
        await ApprovedBomAsync(chair.ItemId, (seat.ItemId, 1m, 0m));
        await ApprovedBomAsync(seat.ItemId, new DateOnly(2027, 3, 1), (fabric.ItemId, 1m, 0m));
        await RoutedAsync(chair.ItemId);
        await RoutedAsync(seat.ItemId);
        await CountAsync(fabric.ItemId, 100);
        var plan = await production.NewPlanAsync();
        await (await production.AddPlanLineAsync(plan.PlanId, chair.ItemId, 5)).ReadAsync<PlanDetails>(); // seats needed 1 February
        await (await production.AddPlanLineAsync(plan.PlanId, seat.ItemId, 8, start: new DateOnly(2027, 3, 1), finish: new DateOnly(2027, 3, 5)))
            .ReadAsync<PlanDetails>();

        await (await ApproveAsync(plan.PlanId)).ReadAsync<PlanDetails>();
        var saved = await RequirementsAsync(plan.PlanId);

        Assert.Equal(
            new Dictionary<int, decimal> { [seat.ItemId] = 5m },
            Assert.Single(await RequisitionsAsync(plan.PlanId)).Lines.ToDictionary(line => line.ItemId, line => line.Quantity));
        Assert.Equal((5m, 0m, 8m, 5m, new DateOnly(2027, 2, 1)), Components(saved)[seat.ItemId]);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-5")]
    public async Task Sub_assembly_line_before_the_plan_period()
    {
        var (table, _, _, _) = await FactoryAsync();
        var plan = await production.NewPlanAsync(); // from 1 January
        await (await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 10, start: new DateOnly(2027, 1, 2), finish: new DateOnly(2027, 1, 9)))
            .ReadAsync<PlanDetails>();

        var preview = await production.GetAsync($"/api/production-plans/{plan.PlanId}/requirements", Cancel);
        var approve = await ApproveAsync(plan.PlanId); // the legs would start on 29 December

        await preview.AssertProblemAsync(HttpStatusCode.Conflict, "sub_assembly_before_period");
        await approve.AssertProblemAsync(HttpStatusCode.Conflict, "sub_assembly_before_period");
        var after = await production.GetPlanAsync(plan.PlanId);
        Assert.Equal(("DRAFT", 1), (after.Status, after.Lines.Count));
        Assert.Equal(0L, await api.QueryAsync<long>(
            "SELECT count(*) FROM planning.material_requirement JOIN planning.production_plan_line USING (production_plan_line_id) WHERE production_plan_id = $1", plan.PlanId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Every_line_needs_an_approved_BOM_in_effect_and_an_approved_routing()
    {
        var unrouted = await admin.NewItemAsync(consumable: false);
        var later = await admin.NewItemAsync(consumable: false);
        var part = await admin.NewItemAsync(manufacturable: false);
        await ApprovedBomAsync(unrouted.ItemId, (part.ItemId, 1m, 0m));
        await ApprovedBomAsync(later.ItemId, new DateOnly(2027, 3, 1), (part.ItemId, 1m, 0m));
        await RoutedAsync(later.ItemId);
        var noRouting = await production.NewPlanAsync();
        await (await production.AddPlanLineAsync(noRouting.PlanId, unrouted.ItemId, 1)).ReadAsync<PlanDetails>();
        var noBomYet = await production.NewPlanAsync();
        await (await production.AddPlanLineAsync(noBomYet.PlanId, later.ItemId, 1)).ReadAsync<PlanDetails>(); // starts 1 February

        await (await ApproveAsync(noRouting.PlanId)).AssertProblemAsync(HttpStatusCode.Conflict, "no_approved_routing");
        await (await ApproveAsync(noBomYet.PlanId)).AssertProblemAsync(HttpStatusCode.Conflict, "no_bom_in_effect");
    }

    [Fact]
    public async Task A_part_with_no_approved_routing_is_bought_if_it_can_be()
    {
        var chair = await admin.NewItemAsync(consumable: false);
        var seat = await admin.NewItemAsync(purchasable: true); // made and bought, but not routed yet
        var back = await admin.NewItemAsync(); // made only, not routed yet
        var fabric = await admin.NewItemAsync(manufacturable: false);
        await ApprovedBomAsync(chair.ItemId, (seat.ItemId, 1m, 0m));
        await ApprovedBomAsync(seat.ItemId, (fabric.ItemId, 1m, 0m));
        await RoutedAsync(chair.ItemId);
        var stool = await admin.NewItemAsync(consumable: false);
        await ApprovedBomAsync(stool.ItemId, (back.ItemId, 1m, 0m));
        await ApprovedBomAsync(back.ItemId, (fabric.ItemId, 1m, 0m));
        await RoutedAsync(stool.ItemId);
        var chairs = await production.NewPlanAsync();
        await (await production.AddPlanLineAsync(chairs.PlanId, chair.ItemId, 5)).ReadAsync<PlanDetails>();
        var stools = await production.NewPlanAsync();
        await (await production.AddPlanLineAsync(stools.PlanId, stool.ItemId, 5)).ReadAsync<PlanDetails>();

        var bought = await (await ApproveAsync(chairs.PlanId)).ReadAsync<PlanDetails>();
        var unmade = await ApproveAsync(stools.PlanId);

        Assert.Single(bought.Lines);
        Assert.Equal(
            new Dictionary<int, decimal> { [seat.ItemId] = 5m },
            Assert.Single(await RequisitionsAsync(chairs.PlanId)).Lines.ToDictionary(line => line.ItemId, line => line.Quantity));
        await unmade.AssertProblemAsync(HttpStatusCode.Conflict, "no_approved_routing");
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task A_part_that_can_be_made_or_bought_is_made_when_its_BOM_is_in_effect()
    {
        var chair = await admin.NewItemAsync(consumable: false);
        var seat = await admin.NewItemAsync(purchasable: true, leadTimeDays: 4); // made and bought
        var fabric = await admin.NewItemAsync(manufacturable: false);
        await ApprovedBomAsync(chair.ItemId, (seat.ItemId, 1m, 0m));
        await ApprovedBomAsync(seat.ItemId, new DateOnly(2027, 3, 1), (fabric.ItemId, 1m, 0m)); // only from March
        await RoutedAsync(chair.ItemId);
        await RoutedAsync(seat.ItemId);
        await CountAsync(fabric.ItemId, 100);
        var february = await production.NewPlanAsync();
        await (await production.AddPlanLineAsync(february.PlanId, chair.ItemId, 5)).ReadAsync<PlanDetails>(); // seats needed 1 February
        var march = await production.NewPlanAsync();
        await (await production.AddPlanLineAsync(march.PlanId, chair.ItemId, 5, start: new DateOnly(2027, 3, 20), finish: new DateOnly(2027, 3, 25)))
            .ReadAsync<PlanDetails>();

        var bought = await (await ApproveAsync(february.PlanId)).ReadAsync<PlanDetails>();
        var made = await (await ApproveAsync(march.PlanId)).ReadAsync<PlanDetails>();

        Assert.Single(bought.Lines);
        Assert.Equal([seat.ItemId], Assert.Single(await RequisitionsAsync(february.PlanId)).Lines.Select(line => line.ItemId));
        Assert.Equal((seat.ItemId, 5m, new DateOnly(2027, 3, 15), new DateOnly(2027, 3, 19)),
            made.Lines[1] is var line ? (line.ItemId, line.PlannedQuantity, line.PlannedStartDate, line.PlannedFinishDate) : default);
        Assert.Empty(await RequisitionsAsync(march.PlanId));
        await api.AssertConsistentAsync();
    }

    [Theory]
    [Trait("Rule", "MFG-23")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_part_whose_BOM_starts_after_production_would_have_to_is_bought_if_it_can_be(bool purchasable)
    {
        var chair = await admin.NewItemAsync(consumable: false);
        var seat = await admin.NewItemAsync(purchasable: purchasable, leadTimeDays: 4);
        var fabric = await admin.NewItemAsync(manufacturable: false);
        await ApprovedBomAsync(chair.ItemId, (seat.ItemId, 1m, 0m));
        await ApprovedBomAsync(seat.ItemId, new DateOnly(2027, 2, 1), (fabric.ItemId, 1m, 0m));
        await RoutedAsync(chair.ItemId);
        await RoutedAsync(seat.ItemId);
        await CountAsync(seat.ItemId, 2);
        await CountAsync(fabric.ItemId, 100);
        var plan = await production.NewPlanAsync();
        // The 2 seats in stock cover 2 January. 5 are short on 1 February: made, they'd start on 27 January, before their BOM.
        await (await production.AddPlanLineAsync(plan.PlanId, chair.ItemId, 2, start: new DateOnly(2027, 1, 2), finish: new DateOnly(2027, 1, 5))).ReadAsync<PlanDetails>();
        await (await production.AddPlanLineAsync(plan.PlanId, chair.ItemId, 5)).ReadAsync<PlanDetails>();

        var preview = await production.GetAsync($"/api/production-plans/{plan.PlanId}/requirements", Cancel);
        var approve = await ApproveAsync(plan.PlanId);

        if (purchasable)
        {
            var previewed = await preview.ReadAsync<PlanRequirements>();
            Assert.Empty(previewed.LinesToAdd);
            Assert.Equal((7m, 2m, 0m, 5m, new DateOnly(2027, 1, 2)), Components(previewed)[seat.ItemId]);
            Assert.Equal(2, (await approve.ReadAsync<PlanDetails>()).Lines.Count);
            Assert.Equal(Components(previewed), Components(await RequirementsAsync(plan.PlanId)));
            var call = Assert.Single(await RequisitionsAsync(plan.PlanId));
            Assert.Equal([(seat.ItemId, 5m)], call.Lines.Select(line => (line.ItemId, line.Quantity)));
            Assert.Equal(new DateOnly(2027, 2, 1), call.RequiredBy);
        }
        else
        {
            await preview.AssertProblemAsync(HttpStatusCode.Conflict, "no_bom_in_effect");
            await approve.AssertProblemAsync(HttpStatusCode.Conflict, "no_bom_in_effect");
            Assert.Empty(await RequisitionsAsync(plan.PlanId));
        }
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task A_part_is_made_if_its_BOM_is_in_effect_when_production_starts_even_if_it_ends_before_the_part_is_short()
    {
        var chair = await admin.NewItemAsync(consumable: false);
        var seat = await admin.NewItemAsync(leadTimeDays: 4);
        var fabric = await admin.NewItemAsync(manufacturable: false);
        await ApprovedBomAsync(chair.ItemId, (seat.ItemId, 1m, 0m));
        await ApprovedBomAsync(seat.ItemId, January, new DateOnly(2027, 1, 30), (fabric.ItemId, 1m, 0m));
        await RoutedAsync(chair.ItemId);
        await RoutedAsync(seat.ItemId);
        await CountAsync(fabric.ItemId, 100);
        var plan = await production.NewPlanAsync();
        await (await production.AddPlanLineAsync(plan.PlanId, chair.ItemId, 5)).ReadAsync<PlanDetails>(); // seats needed 1 February

        var preview = await RequirementsAsync(plan.PlanId);
        var approved = await (await ApproveAsync(plan.PlanId)).ReadAsync<PlanDetails>();

        Assert.Equal([(seat.ItemId, 5m, new DateOnly(2027, 1, 27), new DateOnly(2027, 1, 31))],
            preview.LinesToAdd.Select(line => (line.ItemId, line.PlannedQuantity, line.PlannedStartDate, line.PlannedFinishDate)));
        Assert.Equal([(chair.ItemId, 5m), (seat.ItemId, 5m)], approved.Lines.Select(line => (line.ItemId, line.PlannedQuantity)));
        Assert.Empty(await RequisitionsAsync(plan.PlanId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-5")]
    public async Task A_sub_assembly_too_late_to_make_in_the_period_is_bought_if_it_can_be()
    {
        var (table, legs, _, screws) = await FactoryAsync(legsCanBeBought: true);
        var plan = await production.NewPlanAsync(); // from 1 January
        await (await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 10, start: new DateOnly(2027, 1, 2), finish: new DateOnly(2027, 1, 9)))
            .ReadAsync<PlanDetails>();

        var approved = await (await ApproveAsync(plan.PlanId)).ReadAsync<PlanDetails>(); // making the legs would start on 29 December

        // Legs: 41.2 needed, 15 in stock: buy 27, and no wood for them. Screws: buy 4, as when the legs are made.
        Assert.Equal(
            new Dictionary<int, decimal> { [legs.ItemId] = 27m, [screws.ItemId] = 4m },
            Assert.Single(await RequisitionsAsync(plan.PlanId)).Lines.ToDictionary(line => line.ItemId, line => line.Quantity));
        Assert.Equal([table.ItemId], approved.Lines.Select(line => line.ItemId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Only_a_draft_with_lines_is_approved_and_only_once()
    {
        var (table, _, _, _) = await FactoryAsync();
        var empty = await production.NewPlanAsync();
        var plan = await production.NewPlanAsync();
        await (await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 10)).ReadAsync<PlanDetails>();

        var approveEmpty = await ApproveAsync(empty.PlanId);
        var responses = await Http.ParallelAsync(2, _ => ApproveAsync(plan.PlanId));

        await approveEmpty.AssertProblemAsync(HttpStatusCode.Conflict, "plan_has_no_lines");
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
        await responses.Single(response => response.StatusCode != HttpStatusCode.OK).AssertProblemAsync(HttpStatusCode.Conflict, "plan_not_draft");
        Assert.Single(await RequisitionsAsync(plan.PlanId));
        Assert.Equal(2, (await production.GetPlanAsync(plan.PlanId)).Lines.Count); // legs added once
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task A_plan_closes_once_approved_and_its_production_orders_are_done()
    {
        var (table, _, _, _) = await FactoryAsync();
        var plan = await production.NewPlanAsync();
        await (await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 2)).ReadAsync<PlanDetails>();
        // Sample data: PP-2026-11 is approved, and some of its production orders aren't finished.
        var sample = await api.QueryAsync<int>("SELECT production_plan_id FROM planning.production_plan WHERE plan_no = 'PP-2026-11'");

        var closeDraft = await CloseAsync(plan.PlanId);
        await (await ApproveAsync(plan.PlanId)).ReadAsync<PlanDetails>();
        var closed = await (await CloseAsync(plan.PlanId)).ReadAsync<PlanDetails>();
        var closeAgain = await CloseAsync(plan.PlanId);
        var closeSample = await CloseAsync(sample);

        await closeDraft.AssertProblemAsync(HttpStatusCode.Conflict, "plan_not_approved");
        Assert.Equal(("CLOSED", "Closed"), (closed.Status, closed.StatusLabel));
        await closeAgain.AssertProblemAsync(HttpStatusCode.Conflict, "plan_not_approved");
        await closeSample.AssertProblemAsync(HttpStatusCode.Conflict, "plan_has_open_orders");
        await api.AssertConsistentAsync();
    }

    [Theory]
    [InlineData(null, "CANCELLED")]
    [InlineData("reject", "REJECTED")]
    [InlineData("approve", "APPROVED")] // Purchasing may be ordering it already
    [InlineData("order", "CLOSED")] // all of it is on a purchase order, which stands
    [Trait("Rule", "MFG-23")]
    public async Task Closing_a_plan_withdraws_its_requisition_unless_Purchasing_has_dealt_with_it(string? action, string expected)
    {
        var factory = await api.ApprovedPlanAsync(admin, production);
        var other = await api.ApprovedPlanAsync(admin, production);
        var purchasing = api.LoginAs(ErpRoles.Purchasing);
        async Task<RequisitionSummary> RequisitionAsync(int planId) =>
            Assert.Single((await (await production.GetAsync($"/api/purchase-requisitions?productionPlanId={planId}", Cancel)).ReadAsync<Paged<RequisitionSummary>>()).Items);
        var requisition = await RequisitionAsync(factory.PlanId);
        if (action is not null)
        {
            var decision = action == "order" ? "approve" : action;
            var decided = await (await purchasing.PostWithKeyAsync($"/api/purchase-requisitions/{requisition.RequisitionId}/{decision}", new { })).ReadAsync<RequisitionDetails>();
            if (action == "order")
            {
                await (await purchasing.PostAsJsonAsync("/api/purchase-orders", new
                {
                    supplierId = await api.QueryAsync<int>("SELECT min(supplier_id) FROM core.supplier WHERE is_active"),
                    expectedOn = decided.RequiredBy,
                    lines = decided.Lines.Select(line => new { requisitionLineId = line.RequisitionLineId, quantity = line.Quantity, unitPrice = 10m }),
                }, Cancel)).ReadAsync<OrderDetails>();
            }
        }

        var closed = await (await CloseAsync(factory.PlanId)).ReadAsync<PlanDetails>();

        var after = await (await production.GetAsync($"/api/purchase-requisitions/{requisition.RequisitionId}", Cancel)).ReadAsync<RequisitionDetails>();
        Assert.Equal(("SUBMITTED", expected), (requisition.Status, after.Status));
        Assert.Equal(action is null, after.Notes!.EndsWith($". Withdrawn: production plan {closed.PlanNo} was closed", StringComparison.Ordinal));
        Assert.Equal("SUBMITTED", (await RequisitionAsync(other.PlanId)).Status);
        Assert.Equal(action == "order" ? 1L : 0L, await api.QueryAsync<long>(
            """
            SELECT count(DISTINCT o.order_id) FROM purchasing.purchase_order o
            JOIN purchasing.purchase_order_line l USING (order_id)
            JOIN purchasing.purchase_requisition_line r USING (requisition_line_id)
            WHERE r.requisition_id = $1 AND o.status <> 'CANCELLED'
            """, requisition.RequisitionId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task The_sample_plans_saved_requirements_can_be_read()
    {
        var sample = await api.QueryAsync<int>("SELECT production_plan_id FROM planning.production_plan WHERE plan_no = 'PP-2026-11'");
        var components = await api.QueryAsync<long>(
            "SELECT count(DISTINCT component_item_id) FROM planning.material_requirement JOIN planning.production_plan_line USING (production_plan_line_id) WHERE production_plan_id = $1",
            sample);

        var requirements = await RequirementsAsync(sample);

        Assert.False(requirements.IsPreview);
        Assert.Equal(components, requirements.Components.Count);
        Assert.All(requirements.Components, component => Assert.True(component.GrossRequirement > 0 && component.ToBuy >= 0));
    }

    private static Dictionary<int, (decimal, decimal, decimal, decimal, DateOnly)> Components(PlanRequirements requirements) =>
        requirements.Components.ToDictionary(
            component => component.ItemId,
            component => (component.GrossRequirement, component.OnHand, component.PlannedProduction, component.ToBuy, component.NeededBy));

    /// <summary>Each component's stock on hand, what other plans claim of it, and what the plan buys of it.</summary>
    private static Dictionary<int, (decimal, decimal, decimal)> Stock(PlanRequirements requirements) =>
        requirements.Components.ToDictionary(
            component => component.ItemId,
            component => (component.OnHand, component.ClaimedByOtherPlans, component.ToBuy));

    /// <summary>A draft plan with one line for that many tables, made from 1 to 10 February 2027.</summary>
    private async Task<PlanDetails> PlanForTablesAsync(int tableId, decimal tables)
    {
        var plan = await production.NewPlanAsync();
        return await (await production.AddPlanLineAsync(plan.PlanId, tableId, tables)).ReadAsync<PlanDetails>();
    }

    /// <summary>An approved plan's line for 20 tables, each of one panel with 5% scrap.</summary>
    private async Task<(int Panel, int Line)> TwentyTablesAsync()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var panel = await admin.NewItemAsync(manufacturable: false, purchasable: true);
        await ApprovedBomAsync(table.ItemId, (panel.ItemId, 1m, 5m));
        await RoutedAsync(table.ItemId);
        var plan = await PlanForTablesAsync(table.ItemId, 20);
        await (await ApproveAsync(plan.PlanId)).ReadAsync<PlanDetails>();
        return (panel.ItemId, plan.Lines[0].PlanLineId);
    }

    private async Task<PlanRequirements> RequirementsAsync(int planId) =>
        await (await production.GetAsync($"/api/production-plans/{planId}/requirements", Cancel)).ReadAsync<PlanRequirements>();

    private Task<HttpResponseMessage> ApproveAsync(int planId) => production.PostWithKeyAsync($"/api/production-plans/{planId}/approve", new { });

    private Task<HttpResponseMessage> CloseAsync(int planId) => production.PostWithKeyAsync($"/api/production-plans/{planId}/close", new { });

    private Task ApprovedBomAsync(int itemId, params (int Component, decimal Quantity, decimal Scrap)[] lines) => ApprovedBomAsync(itemId, January, lines);

    private Task ApprovedBomAsync(int itemId, DateOnly from, params (int Component, decimal Quantity, decimal Scrap)[] lines) => ApprovedBomAsync(itemId, from, null, lines);

    private async Task ApprovedBomAsync(int itemId, DateOnly from, DateOnly? to, params (int Component, decimal Quantity, decimal Scrap)[] lines)
    {
        var bom = await production.NewBomAsync(itemId, from, to);
        foreach (var (component, quantity, scrap) in lines)
        {
            await (await production.AddLineAsync(bom.BomId, component, quantity, scrap)).ReadAsync<object>();
        }
        await (await production.ApproveAsync(bom.BomId)).ReadAsync<object>();
    }

    private async Task RoutedAsync(int itemId) =>
        await production.RoutingAsync(itemId, [await api.QueryAsync<int>("SELECT work_center_id FROM engineering.work_center WHERE work_center_code = 'WC-MONTAJ'")], approve: true);

    private async Task CountAsync(int itemId, decimal quantity) =>
        await (await production.PostWithKeyAsync("/api/stock/adjustments", new StockCountRequest(1, itemId, quantity, null, "Opening stock"))).ReadAsync<object>();

    private sealed record PlanRequisition(IReadOnlyList<ShortageLine> Lines, DateOnly RequiredBy);

    /// <summary>The purchase requisitions Purchasing actually saved for the plan, with their lines.</summary>
    private async Task<IReadOnlyList<PlanRequisition>> RequisitionsAsync(int planId)
    {
        await using var connection = new NpgsqlConnection(api.ConnectionString);
        await connection.OpenAsync(Cancel);
        await using var command = new NpgsqlCommand(
            """
            SELECT r.requisition_id, r.required_by, l.item_id, l.quantity
            FROM purchasing.purchase_requisition r
            JOIN purchasing.purchase_requisition_line l ON l.requisition_id = r.requisition_id
            WHERE r.production_plan_id = $1
            ORDER BY r.requisition_id, l.line_no
            """, connection);
        command.Parameters.AddWithValue(planId);
        var rows = new List<(int Id, DateOnly RequiredBy, ShortageLine Line)>();
        await using (var reader = await command.ExecuteReaderAsync(Cancel))
        {
            while (await reader.ReadAsync(Cancel))
            {
                rows.Add((reader.GetInt32(0), reader.GetFieldValue<DateOnly>(1), new ShortageLine(reader.GetInt32(2), reader.GetDecimal(3))));
            }
        }
        return [.. rows.GroupBy(row => (row.Id, row.RequiredBy))
            .Select(group => new PlanRequisition([.. group.Select(row => row.Line)], group.Key.RequiredBy))];
    }

    private Task<int> EmployeeIdAsync() =>
        api.QueryAsync<int>("SELECT employee_id FROM core.employee WHERE employee_no = $1", Erp.Core.Accounts.DevelopmentUsers.For(ErpRoles.Production).EmployeeNo);
}
