using System.Net;
using Erp.Core.Features.Items;
using Erp.IntegrationTests.Infrastructure;
using Erp.Inventory.Features.Stock;
using Erp.Manufacturing.Features.Orders;
using Erp.Manufacturing.Features.Plans;
using Erp.Shared.Contracts.Purchasing;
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

        // Legs: 10 x 4 x 1.03 = 41.2 needed, 15 in stock: make 27 (whole pieces), finishing the day before the tables
        // start and starting 3 days earlier. Wood: 27 x 0.06 x 1.08 = 1.7496 for the legs, 0.5 in stock: buy 1.250.
        // Screws: 10 x 0.5 = 5 packs, 1 in stock: buy 4.
        Assert.True(preview.IsPreview);
        Assert.Equal([(legs.ItemId, 27m, new DateOnly(2027, 2, 6), new DateOnly(2027, 2, 9))],
            preview.LinesToAdd.Select(line => (line.ItemId, line.PlannedQuantity, line.PlannedStartDate, line.PlannedFinishDate)));
        var expected = new Dictionary<int, (decimal, decimal, decimal, decimal, DateOnly)>
        {
            [legs.ItemId] = (41.2m, 15m, 27m, 0m, new DateOnly(2027, 2, 10)),
            [screws.ItemId] = (5m, 1m, 0m, 4m, new DateOnly(2027, 2, 10)),
            [wood.ItemId] = (1.7496m, 0.5m, 0m, 1.25m, new DateOnly(2027, 2, 6)),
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
        await (await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 2)).ReadAsync<PlanDetails>(); // 8.24 legs, 1 pack of screws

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
        var first = await PlanForTablesAsync(table.ItemId, 2); // 8.24 legs and 1 pack: stock covers it
        await (await ApproveAsync(first.PlanId)).ReadAsync<PlanDetails>();
        var second = await PlanForTablesAsync(table.ItemId, 2);

        var preview = await RequirementsAsync(second.PlanId);
        var approved = await (await ApproveAsync(second.PlanId)).ReadAsync<PlanDetails>();
        var saved = await RequirementsAsync(second.PlanId);

        // Legs: 15 on hand, 8.24 claimed by the first plan: 6.76 left for 8.24 needed, so make 2. Screws: the first plan
        // claims the only pack, so buy 1. Wood: the first plan makes no legs, so the 0.5 m3 covers the 0.1296 for 2 legs.
        var expected = new Dictionary<int, (decimal, decimal, decimal)>
        {
            [legs.ItemId] = (15m, 8.24m, 0m),
            [screws.ItemId] = (1m, 1m, 1m),
            [wood.ItemId] = (0.5m, 0m, 0m),
        };
        Assert.Equal(expected, Stock(preview));
        Assert.Equal(expected, Stock(saved));
        Assert.Equal([(table.ItemId, 2m), (legs.ItemId, 2m)], approved.Lines.Select(line => (line.ItemId, line.PlannedQuantity)));
        Assert.Equal(
            new Dictionary<int, decimal> { [screws.ItemId] = 1m },
            Assert.Single(await RequisitionsAsync(second.PlanId)).Lines.ToDictionary(line => line.ItemId, line => line.Quantity));
        Assert.Equal(1L, await api.QueryAsync<long>(
            "SELECT count(*) FROM planning.plan_stock_snapshot WHERE production_plan_id = $1 AND item_id = $2 AND claimed_quantity = 8.24", second.PlanId, legs.ItemId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-23")]
    public async Task A_plan_that_makes_some_of_what_it_needs_claims_only_the_rest()
    {
        var (table, legs, wood, _) = await FactoryAsync();
        var first = await PlanForTablesAsync(table.ItemId, 10); // 41.2 legs: 15 from stock, 27 made
        await (await ApproveAsync(first.PlanId)).ReadAsync<PlanDetails>();
        var second = await PlanForTablesAsync(table.ItemId, 2);

        var preview = await RequirementsAsync(second.PlanId);

        // The first plan claims 41.2 - 27 = 14.2 legs, leaving 0.8 for the 8.24 needed: make 8. It claims all the wood
        // its 27 legs need (1.7496), so the 8 legs' 0.5184 is bought, rounded up.
        Assert.Equal([(legs.ItemId, 8m)], preview.LinesToAdd.Select(line => (line.ItemId, line.PlannedQuantity)));
        Assert.Equal((15m, 14.2m, 0m), Stock(preview)[legs.ItemId]);
        Assert.Equal((0.5m, 1.7496m, 0.519m), Stock(preview)[wood.ItemId]);
    }

    [Theory]
    [InlineData(false)] // the customer's legs are only planned
    [InlineData(true)] // or already on an unfinished production order
    [Trait("Rule", "MFG-23")]
    public async Task What_a_plan_makes_for_a_customer_does_not_lower_its_claim(bool ordered)
    {
        var (table, legs, _, _) = await FactoryAsync();
        var first = await PlanForTablesAsync(table.ItemId, 2); // 8.24 legs, from the 15 in stock
        var customer = await api.NewSalesOrderLineAsync(legs.ItemId, 8);
        await (await production.AddPlanLineAsync(first.PlanId, legs.ItemId, 8, customer)).ReadAsync<PlanDetails>();
        // Sales keeps the planned quantity; its stand-in on this branch doesn't, so set it here.
        await api.ExecuteAsync("UPDATE sales.sales_order_line SET planned_quantity = 8 WHERE order_line_id = $1", customer);
        var approved = await (await ApproveAsync(first.PlanId)).ReadAsync<PlanDetails>();
        var customerLine = Assert.Single(approved.Lines, line => line.SalesOrderLineId == customer);
        if (ordered)
        {
            await (await production.CreateOrderAsync(customerLine.PlanLineId, 8)).ReadAsync<ProductionOrderDetails>();
        }
        var second = await PlanForTablesAsync(table.ItemId, 2);

        var preview = await RequirementsAsync(second.PlanId);

        // The 8 legs being made go to the customer, so the first plan still claims all 8.24 it needs: 6.76 are left, make 2.
        Assert.Equal((15m, 8.24m, 0m), Stock(preview)[legs.ItemId]);
        Assert.Equal([(legs.ItemId, 2m)], preview.LinesToAdd.Select(line => (line.ItemId, line.PlannedQuantity)));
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

        Assert.Equal((15m, 8.24m, 0m), before[legs.ItemId]);
        Assert.Equal((15m, 0m, 0m), after[legs.ItemId]);
    }

    [Fact]
    public async Task Legs_the_plan_makes_count_only_if_they_are_finished_before_they_are_needed()
    {
        var (table, legs, _, _) = await FactoryAsync();
        // The tables start on 1 February and need 41.2 legs; 15 are in stock. 27 more are ready on 20 February, or on 31 January.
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

        // 26.2 are missing on 1 February: another 27, finished the day before. The late line stays as planned.
        Assert.Equal([(legs.ItemId, 27m, new DateOnly(2027, 1, 28), new DateOnly(2027, 1, 31))],
            preview.LinesToAdd.Select(line => (line.ItemId, line.PlannedQuantity, line.PlannedStartDate, line.PlannedFinishDate)));
        Assert.Equal([(table.ItemId, 10m), (legs.ItemId, 27m), (legs.ItemId, 27m)], approved.Lines.Select(line => (line.ItemId, line.PlannedQuantity)));
        Assert.Equal((41.2m, 15m, 54m, 0m, new DateOnly(2027, 2, 1)), Components(preview)[legs.ItemId]);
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
        // One table on 2 January and ten on 1 February need 4.12 and 41.2 legs. The 15 in stock cover the first.
        await (await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 1, start: new DateOnly(2027, 1, 2), finish: new DateOnly(2027, 1, 5))).ReadAsync<PlanDetails>();
        await (await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 10)).ReadAsync<PlanDetails>();

        var preview = await RequirementsAsync(plan.PlanId);
        var approved = await (await ApproveAsync(plan.PlanId)).ReadAsync<PlanDetails>();
        var call = Assert.Single(await RequisitionsAsync(plan.PlanId));

        // 45.32 less 15 is 30.32 short on 1 February: 31 legs, finished the day before, not before 2 January.
        Assert.Equal([(legs.ItemId, 31m, new DateOnly(2027, 1, 28), new DateOnly(2027, 1, 31))],
            preview.LinesToAdd.Select(line => (line.ItemId, line.PlannedQuantity, line.PlannedStartDate, line.PlannedFinishDate)));
        Assert.Equal((legs.ItemId, 31m, new DateOnly(2027, 1, 28)), approved.Lines[2] is var line ? (line.ItemId, line.PlannedQuantity, line.PlannedStartDate) : default);
        Assert.Equal((45.32m, 15m, 31m, 0m, new DateOnly(2027, 1, 2)), Components(preview)[legs.ItemId]); // still first needed on 2 January
        // Wood: 31 x 0.06 x 1.08 = 2.0088 for the legs on 28 January, 0.5 in stock. Screws: 5.5 packs, 1 in stock, short from 1 February.
        Assert.Equal(
            new Dictionary<int, decimal> { [wood.ItemId] = 1.509m, [screws.ItemId] = 5m },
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
