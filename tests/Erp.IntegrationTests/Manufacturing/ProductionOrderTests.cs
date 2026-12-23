using System.Net;
using System.Net.Http.Json;
using Erp.Core.Features.Items;
using Erp.IntegrationTests.Infrastructure;
using Erp.Manufacturing.Features.Boms;
using Erp.Manufacturing.Features.Orders;
using Erp.Manufacturing.Features.Plans;
using Erp.Shared.Contracts.Manufacturing;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Manufacturing;

/// <summary>
/// Production orders: created from approved plans (MFG-9 to MFG-12), statuses in a fixed order (MFG-13), operations,
/// and handing orders over (HR-7, through IProductionOrderQueries).
/// </summary>
public sealed class ProductionOrderTests(ErpApi api) : IClassFixture<ErpApi>
{
    private readonly HttpClient production = api.LoginAs(ErpRoles.Production);
    private readonly HttpClient admin = api.LoginAs(ErpRoles.Admin);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>The shared factory: an approved plan making 10 tables from screws and wood (<see cref="ProductionData"/>).</summary>
    private async Task<(ItemDetails Table, int BomId, int PlanId, int LineId)> ApprovedPlanAsync()
    {
        var factory = await api.ApprovedPlanAsync(admin, production);
        return (factory.Table, factory.BomId, factory.PlanId, factory.LineId);
    }

    [Fact]
    public async Task Production_creates_an_order_for_part_of_an_approved_plan_line()
    {
        var (table, bomId, planId, lineId) = await ApprovedPlanAsync();

        var created = await CreateAsync(lineId, 3);
        var order = await created.ReadAsync<ProductionOrderDetails>();

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal($"/api/production-orders/{order.ProductionOrderId}", created.Headers.Location?.AbsolutePath);
        Assert.Matches("^UE-2027-[0-9]{4}$", order.OrderNo);
        Assert.Equal(("PLANNED", "Planned", planId, table.ItemId, bomId, "A"), (order.Status, order.StatusLabel, order.PlanId, order.ItemId, order.BomId, order.RoutingRevision));
        Assert.Equal((new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 10), await EmployeeIdAsync()), (order.PlannedStartDate, order.PlannedFinishDate, order.ResponsibleEmployeeId));
        // 3 tables need 1.5 packs of screws, rounded up to whole packs, and 3 x 0.1 x 1.1 = 0.33 m3 of wood (MFG-15).
        Assert.Equal([("PACK", 2m, 0m), ("M3", 0.33m, 0m)], order.Components.Select(component => (component.UnitCode, component.RequiredQuantity, component.IssuedQuantity)));
        // Each step: 15 minutes to set up, 4.5 minutes a table.
        Assert.Equal([(10, 15m, 13.5m, "WAITING", "Waiting"), (20, 15m, 13.5m, "WAITING", "Waiting")],
            order.Operations.Select(operation => (operation.OperationNo, operation.PlannedSetupMinutes, operation.PlannedRunMinutes, operation.Status, operation.StatusLabel)));
        Assert.Equal(3m, await AssignedAsync(lineId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task The_quantity_is_whole_for_pieces_and_the_line_must_exist()
    {
        var (_, _, _, lineId) = await ApprovedPlanAsync();

        await (await CreateAsync(lineId, 2.5m)).AssertProblemAsync(HttpStatusCode.BadRequest, "fractional_quantity");
        await (await CreateAsync(999_999, 1)).AssertProblemAsync(HttpStatusCode.BadRequest, "unknown_plan_line");
        Assert.Equal(0m, await AssignedAsync(lineId));
    }

    // MFG-12: production starts only from an approved plan.

    [Fact]
    [Trait("Rule", "MFG-12")]
    public async Task Production_order_from_a_plan_that_is_not_approved()
    {
        var (table, _, planId, _) = await ApprovedPlanAsync();
        var draft = await production.NewPlanAsync();
        var draftLine = (await (await production.AddPlanLineAsync(draft.PlanId, table.ItemId, 5)).ReadAsync<PlanDetails>()).Lines.Single();
        var closedLine = (await production.GetPlanAsync(planId)).Lines.Single();
        await (await production.PostWithKeyAsync($"/api/production-plans/{planId}/close", new { })).ReadAsync<PlanDetails>();

        await (await CreateAsync(draftLine.PlanLineId, 1)).AssertProblemAsync(HttpStatusCode.Conflict, "plan_not_approved");
        await (await CreateAsync(closedLine.PlanLineId, 1)).AssertProblemAsync(HttpStatusCode.Conflict, "plan_not_approved");
        await api.AssertConsistentAsync();
    }

    // MFG-10: production orders that aren't cancelled can't exceed the plan line quantity.

    [Fact]
    [Trait("Rule", "MFG-10")]
    public async Task Production_orders_above_plan_line_quantity()
    {
        var (_, _, _, lineId) = await ApprovedPlanAsync();

        await (await CreateAsync(lineId, 7)).ReadAsync<ProductionOrderDetails>();
        var tooMany = await CreateAsync(lineId, 4);

        await tooMany.AssertProblemAsync(HttpStatusCode.Conflict, "order_exceeds_plan_line");
        Assert.Equal(7m, await AssignedAsync(lineId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-10")]
    public async Task Orders_at_once_take_no_more_than_the_plan_line_has()
    {
        var (_, _, _, lineId) = await ApprovedPlanAsync(); // 10 tables

        var responses = await Http.ParallelAsync(20, _ => CreateAsync(lineId, 1));

        var created = responses.Where(response => response.StatusCode == HttpStatusCode.Created).ToList();
        Assert.Equal(10, created.Count);
        foreach (var refused in responses.Except(created))
        {
            await refused.AssertProblemAsync(HttpStatusCode.Conflict, "order_exceeds_plan_line");
        }
        Assert.Equal(10, (await Task.WhenAll(created.Select(response => response.ReadAsync<ProductionOrderDetails>()))).Select(order => order.OrderNo).Distinct().Count());
        Assert.Equal(10m, await AssignedAsync(lineId));
        await api.AssertConsistentAsync();
    }

    // MFG-9: an order uses an approved routing and a BOM approved and in effect on its planned start.

    [Fact]
    [Trait("Rule", "MFG-9")]
    public async Task Production_order_with_a_draft_BOM()
    {
        var (_, bomId, _, lineId) = await ApprovedPlanAsync();
        await (await production.NewRevisionAsync(bomId, new DateOnly(2027, 1, 1))).ReadAsync<BomDetails>(); // a draft only
        await api.ExecuteAsync("UPDATE engineering.bom SET status = 'OBSOLETE' WHERE bom_id = $1", bomId); // the API refuses it: the plan needs it

        var response = await CreateAsync(lineId, 1);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "no_bom_in_effect");
        Assert.Equal(0m, await AssignedAsync(lineId));
    }

    [Fact]
    [Trait("Rule", "MFG-9")]
    public async Task Production_order_without_an_approved_routing_or_before_its_BOM()
    {
        var factory = await api.ApprovedPlanAsync(admin, production, bomFrom: new DateOnly(2027, 1, 20));
        var (table, lineId) = (factory.Table, factory.LineId);

        var beforeBom = await CreateAsync(lineId, 1, start: new DateOnly(2027, 1, 10)); // in the plan's period, before the BOM
        var routing = await api.QueryAsync<int>("SELECT routing_id FROM engineering.routing WHERE item_id = $1 AND status = 'APPROVED'", table.ItemId);
        await (await production.MakeRoutingObsoleteAsync(routing)).ReadAsync<object>();
        var noRouting = await CreateAsync(lineId, 1);

        await beforeBom.AssertProblemAsync(HttpStatusCode.Conflict, "no_bom_in_effect");
        await noRouting.AssertProblemAsync(HttpStatusCode.Conflict, "no_approved_routing");
    }

    [Fact]
    [Trait("Rule", "MFG-9")]
    public async Task The_BOM_an_order_uses_is_neither_ended_nor_retired()
    {
        var (_, bomId, _, lineId) = await ApprovedPlanAsync();
        await (await CreateAsync(lineId, 2)).ReadAsync<ProductionOrderDetails>(); // starts 1 February 2027

        var retire = await production.MakeObsoleteAsync(bomId);
        var next = await (await production.NewRevisionAsync(bomId, new DateOnly(2027, 1, 15))).ReadAsync<BomDetails>();
        var replace = await production.ApproveAsync(next.BomId); // would end A on 14 January

        await retire.AssertProblemAsync(HttpStatusCode.Conflict, "bom_in_use");
        await replace.AssertProblemAsync(HttpStatusCode.Conflict, "bom_in_use");
    }

    [Fact]
    [Trait("Rule", "MFG-9")]
    public async Task The_BOM_an_approved_plan_still_has_to_use_is_neither_ended_nor_retired()
    {
        var factory = await api.ApprovedPlanAsync(admin, production); // 10 tables from 1 February 2027, with revision A
        var (bomId, lineId) = (factory.BomId, factory.LineId);
        async Task<HttpResponseMessage> ReplaceFromAsync(DateOnly day) =>
            await production.ApproveAsync((await (await production.NewRevisionAsync(bomId, day)).ReadAsync<BomDetails>()).BomId);

        var retire = await production.MakeObsoleteAsync(bomId);
        var replace = await ReplaceFromAsync(new DateOnly(2027, 2, 1)); // A would end the day before
        await (await CreateAsync(lineId, 6, start: new DateOnly(2027, 1, 10))).ReadAsync<ProductionOrderDetails>(); // starts before A would end
        var fourLeft = await ReplaceFromAsync(new DateOnly(2027, 1, 15));
        var later = await ReplaceFromAsync(new DateOnly(2027, 2, 2)); // the line starts while A is still in effect

        var refused = await retire.AssertProblemAsync(HttpStatusCode.Conflict, "bom_needed_by_plan");
        Assert.Contains("from 2027-02-01", refused.GetProperty("title").GetString(), StringComparison.Ordinal);
        await replace.AssertProblemAsync(HttpStatusCode.Conflict, "bom_needed_by_plan");
        await fourLeft.AssertProblemAsync(HttpStatusCode.Conflict, "bom_needed_by_plan");
        Assert.Equal("APPROVED", (await later.ReadAsync<BomDetails>()).Status);
        Assert.Equal(new DateOnly(2027, 2, 1), (await production.GetBomAsync(bomId)).EffectiveTo);
    }

    [Fact]
    [Trait("Rule", "MFG-9")]
    public async Task A_closed_plan_no_longer_holds_its_BOM()
    {
        var (_, bomId, planId, _) = await ApprovedPlanAsync();
        await (await production.PostWithKeyAsync($"/api/production-plans/{planId}/close", new { })).ReadAsync<object>();

        var retired = await (await production.MakeObsoleteAsync(bomId)).ReadAsync<BomDetails>();

        Assert.Equal("OBSOLETE", retired.Status);
    }

    [Fact]
    [Trait("Rule", "MFG-9")]
    public async Task Approving_a_plan_and_a_new_revision_of_its_BOM_at_once_never_leaves_the_plan_on_the_new_one()
    {
        for (var round = 0; round < 5; round++)
        {
            var factory = await api.ApprovedPlanAsync(admin, production);
            await (await production.PostWithKeyAsync($"/api/production-plans/{factory.PlanId}/close", new { })).ReadAsync<object>();
            var plan = await production.NewPlanAsync();
            var line = (await (await production.AddPlanLineAsync(plan.PlanId, factory.Table.ItemId, 5)).ReadAsync<Erp.Manufacturing.Features.Plans.PlanDetails>()).Lines.Single();
            var next = await (await production.NewRevisionAsync(factory.BomId, new DateOnly(2027, 1, 15))).ReadAsync<BomDetails>();

            var both = await Task.WhenAll(
                production.PostWithKeyAsync($"/api/production-plans/{plan.PlanId}/approve", new { }), production.ApproveAsync(next.BomId));

            // Either the plan came first and keeps revision A, or it was worked out with revision B.
            Assert.Equal(HttpStatusCode.OK, both[0].StatusCode);
            var order = await (await CreateAsync(line.PlanLineId, 5)).ReadAsync<ProductionOrderDetails>();
            Assert.Equal(both[1].IsSuccessStatusCode ? next.BomId : factory.BomId, order.BomId);
        }
    }

    [Fact]
    [Trait("Rule", "MFG-12")]
    public async Task An_order_stays_inside_its_plans_period()
    {
        var (_, _, _, lineId) = await ApprovedPlanAsync(); // the plan runs from January to March 2027

        var before = await CreateAsync(lineId, 1, start: new DateOnly(2026, 12, 28));
        var after = await CreateAsync(lineId, 1, start: new DateOnly(2027, 3, 28)); // would finish on 2 April
        var inside = await CreateAsync(lineId, 1, start: new DateOnly(2027, 3, 26)); // finishes on 31 March

        await before.AssertProblemAsync(HttpStatusCode.Conflict, "order_outside_plan_period");
        await after.AssertProblemAsync(HttpStatusCode.Conflict, "order_outside_plan_period");
        Assert.Equal(HttpStatusCode.Created, inside.StatusCode);
        Assert.Equal(1m, await AssignedAsync(lineId));
    }

    [Fact]
    [Trait("Rule", "MFG-12")]
    public async Task An_order_uses_the_BOM_its_plan_line_was_planned_with()
    {
        var (_, bomId, _, lineId) = await ApprovedPlanAsync(); // revision A from January; the plan line starts on 1 February
        var next = await (await production.NewRevisionAsync(bomId, new DateOnly(2027, 3, 1))).ReadAsync<BomDetails>();
        await (await production.ApproveAsync(next.BomId)).ReadAsync<BomDetails>(); // A now ends on 28 February

        var onNext = await CreateAsync(lineId, 1, start: new DateOnly(2027, 3, 5));
        var onPlanned = await CreateAsync(lineId, 1, start: new DateOnly(2027, 2, 20));

        await onNext.AssertProblemAsync(HttpStatusCode.Conflict, "order_bom_differs_from_plan");
        Assert.Equal(bomId, (await onPlanned.ReadAsync<ProductionOrderDetails>()).BomId);
        Assert.Equal(1m, await AssignedAsync(lineId));
    }

    // MFG-13: statuses change in a fixed order; starting needs a start date and completing a finish date.

    [Fact]
    [Trait("Rule", "MFG-13")]
    public async Task Status_changes_follow_a_fixed_order()
    {
        var (_, _, _, lineId) = await ApprovedPlanAsync();
        var order = await (await CreateAsync(lineId, 2)).ReadAsync<ProductionOrderDetails>();
        var id = order.ProductionOrderId;

        await (await Act(id, "start")).AssertProblemAsync(HttpStatusCode.Conflict, "order_not_released");
        await (await Act(id, "complete")).AssertProblemAsync(HttpStatusCode.Conflict, "order_not_in_progress");
        var released = await (await Act(id, "release")).ReadAsync<ProductionOrderDetails>();
        await (await Act(id, "release")).AssertProblemAsync(HttpStatusCode.Conflict, "order_not_planned");
        await (await Act(id, "start", new DateOnly(2099, 1, 1))).AssertProblemAsync(HttpStatusCode.BadRequest, "posting_date_in_future");
        var started = await (await Act(id, "start", new DateOnly(2026, 12, 1))).ReadAsync<ProductionOrderDetails>();
        // Completing needs something received: receipts come with M3c, which tests completing an order.
        await (await Act(id, "complete")).AssertProblemAsync(HttpStatusCode.Conflict, "nothing_received");

        Assert.Equal(("RELEASED", "Released"), (released.Status, released.StatusLabel));
        Assert.Equal(("IN_PROGRESS", (DateOnly?)new DateOnly(2026, 12, 1)), (started.Status, started.ActualStartDate));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-13")]
    public async Task A_completed_order_is_not_reopened()
    {
        // Sample data: UE-2026-0001 is completed.
        var id = await api.QueryAsync<int>("SELECT production_order_id FROM production.production_order WHERE order_no = 'UE-2026-0001'");

        await (await Act(id, "release")).AssertProblemAsync(HttpStatusCode.Conflict, "order_not_planned");
        await (await Act(id, "start")).AssertProblemAsync(HttpStatusCode.Conflict, "order_not_released");
        await (await Act(id, "complete")).AssertProblemAsync(HttpStatusCode.Conflict, "order_not_in_progress");
    }

    [Fact]
    public async Task Operations_are_started_and_completed_once_the_order_is_in_progress()
    {
        var (_, _, _, lineId) = await ApprovedPlanAsync();
        var order = await (await CreateAsync(lineId, 2)).ReadAsync<ProductionOrderDetails>();
        var (id, cut) = (order.ProductionOrderId, order.Operations[0].OrderOperationId);

        await (await Operation(id, cut, "start")).AssertProblemAsync(HttpStatusCode.Conflict, "order_not_in_progress");
        await (await Act(id, "release")).ReadAsync<ProductionOrderDetails>();
        await (await Act(id, "start")).ReadAsync<ProductionOrderDetails>();
        await (await Operation(id, cut, "complete")).AssertProblemAsync(HttpStatusCode.Conflict, "operation_not_started");
        var started = (await (await Operation(id, cut, "start")).ReadAsync<ProductionOrderDetails>()).Operations[0];
        await (await Operation(id, cut, "start")).AssertProblemAsync(HttpStatusCode.Conflict, "operation_not_waiting");
        var completed = (await (await Operation(id, cut, "complete")).ReadAsync<ProductionOrderDetails>()).Operations[0];
        await (await Operation(id, 999_999, "start")).AssertProblemAsync(HttpStatusCode.NotFound, "order_operation_not_found");

        Assert.Equal(("IN_PROGRESS", "In progress", (int?)await EmployeeIdAsync()), (started.Status, started.StatusLabel, started.OperatorId));
        Assert.Equal("COMPLETED", completed.Status);
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Operations_start_and_complete_in_routing_order()
    {
        var (_, _, _, lineId) = await ApprovedPlanAsync();
        var order = await (await CreateAsync(lineId, 2)).ReadAsync<ProductionOrderDetails>();
        var (id, cut, assemble) = (order.ProductionOrderId, order.Operations[0].OrderOperationId, order.Operations[1].OrderOperationId);
        await (await Act(id, "release")).ReadAsync<ProductionOrderDetails>();
        await (await Act(id, "start")).ReadAsync<ProductionOrderDetails>();

        var beforeCutting = await Operation(id, assemble, "start");
        await (await Operation(id, cut, "start")).ReadAsync<ProductionOrderDetails>();
        var overlapping = await (await Operation(id, assemble, "start")).ReadAsync<ProductionOrderDetails>();
        var assembledFirst = await Operation(id, assemble, "complete");
        await (await Operation(id, cut, "complete")).ReadAsync<ProductionOrderDetails>();
        var done = await (await Operation(id, assemble, "complete")).ReadAsync<ProductionOrderDetails>();

        await beforeCutting.AssertProblemAsync(HttpStatusCode.Conflict, "previous_operation_not_started");
        await assembledFirst.AssertProblemAsync(HttpStatusCode.Conflict, "previous_operation_not_completed");
        Assert.Equal(["IN_PROGRESS", "IN_PROGRESS"], overlapping.Operations.Select(operation => operation.Status));
        Assert.Equal(["COMPLETED", "COMPLETED"], done.Operations.Select(operation => operation.Status));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-15")]
    public async Task Required_quantities_divide_last_so_they_do_not_round_up_a_unit_too_many()
    {
        // A BOM for 3 tables takes 3 legs, so 2 tables take exactly 2. 2 / 3 x 3 comes out a hair over 2 and rounded up to 3.
        var table = await admin.NewItemAsync(consumable: false);
        var legs = await admin.NewItemAsync(manufacturable: false, purchasable: true);
        var bom = await (await production.PostAsJsonAsync("/api/boms", new NewBomRequest(table.ItemId, 3m, new DateOnly(2027, 1, 1), null), Cancel))
            .ReadAsync<BomDetails>();
        await (await production.AddLineAsync(bom.BomId, legs.ItemId, 3m)).ReadAsync<BomDetails>();
        await (await production.ApproveAsync(bom.BomId)).ReadAsync<BomDetails>();
        await production.RoutingAsync(table.ItemId, [await api.WorkCenterAsync("WC-MONTAJ")], approve: true);
        var plan = await production.NewPlanAsync();
        var line = (await (await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 2)).ReadAsync<PlanDetails>()).Lines.Single();
        await (await production.PostWithKeyAsync($"/api/production-plans/{plan.PlanId}/approve", new { })).ReadAsync<PlanDetails>();

        var order = await (await CreateAsync(line.PlanLineId, 2)).ReadAsync<ProductionOrderDetails>();

        Assert.Equal(2m, Assert.Single(order.Components).RequiredQuantity);
        await api.AssertConsistentAsync();
    }

    // HR-7 is HR's rule: these tests check what P2M gives HR for it.

    [Fact]
    public async Task HR_sees_an_employees_open_orders_and_production_hands_them_over()
    {
        var (_, _, _, lineId) = await ApprovedPlanAsync();
        var leaving = await api.CreateEmployeeAsync();
        var successor = await api.CreateEmployeeAsync();
        var order = await (await CreateAsync(lineId, 2, responsible: leaving)).ReadAsync<ProductionOrderDetails>();

        var before = await OpenOrdersAsync(leaving);
        var handedOver = await (await production.PutAsJsonAsync($"/api/production-orders/{order.ProductionOrderId}/responsible",
            new ResponsibleRequest(successor), Cancel)).ReadAsync<ProductionOrderDetails>();

        Assert.Equal([(order.ProductionOrderId, order.OrderNo, "PLANNED")], before.Select(open => (open.Id, open.OrderNo, open.Status)));
        Assert.Equal(successor, handedOver.ResponsibleEmployeeId);
        Assert.Empty(await OpenOrdersAsync(leaving));
        Assert.Equal([order.ProductionOrderId], (await OpenOrdersAsync(successor)).Select(open => open.Id));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Orders_go_only_to_active_employees_and_finished_ones_stay_put()
    {
        var (_, _, _, lineId) = await ApprovedPlanAsync();
        var inactive = await api.CreateEmployeeAsync(isActive: false, employmentStatus: "SUSPENDED"); // inactive, consistently with HR
        var order = await (await CreateAsync(lineId, 2)).ReadAsync<ProductionOrderDetails>();
        var completed = await api.QueryAsync<int>("SELECT production_order_id FROM production.production_order WHERE order_no = 'UE-2026-0001'");

        await (await CreateAsync(lineId, 1, responsible: inactive)).AssertProblemAsync(HttpStatusCode.Conflict, "responsible_not_active");
        await (await production.PutAsJsonAsync($"/api/production-orders/{order.ProductionOrderId}/responsible", new ResponsibleRequest(inactive), Cancel))
            .AssertProblemAsync(HttpStatusCode.Conflict, "responsible_not_active");
        await (await production.PutAsJsonAsync($"/api/production-orders/{completed}/responsible", new ResponsibleRequest(await EmployeeIdAsync()), Cancel))
            .AssertProblemAsync(HttpStatusCode.Conflict, "order_finished");
        Assert.Equal(2m, await AssignedAsync(lineId));
    }

    [Theory]
    [InlineData(ErpRoles.Sales)]
    [InlineData(ErpRoles.HR)]
    public async Task Only_production_and_admins_write_production_orders(string role)
    {
        var client = api.LoginAs(role);

        var write = await client.PostWithKeyAsync("/api/production-orders", new NewOrderRequest(1, 1, null, null, null));
        var read = await client.GetAsync("/api/production-orders?status=PLANNED", Cancel);

        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
    }

    private Task<HttpResponseMessage> CreateAsync(int lineId, decimal quantity, DateOnly? start = null, int? responsible = null) =>
        production.CreateOrderAsync(lineId, quantity, start, responsible);

    private Task<HttpResponseMessage> Act(int orderId, string action, DateOnly? on = null) => production.OrderActionAsync(orderId, action, on);

    private Task<HttpResponseMessage> Operation(int orderId, int operationId, string action) =>
        production.PostWithKeyAsync($"/api/production-orders/{orderId}/operations/{operationId}/{action}", new { });

    private async Task<IReadOnlyList<OpenProductionOrder>> OpenOrdersAsync(int employeeId) =>
        (await production.GetFromJsonAsync<IReadOnlyList<OpenProductionOrder>>($"/test/manufacturing/open-orders/{employeeId}", Cancel))!;

    private Task<decimal> AssignedAsync(int lineId) =>
        api.QueryAsync<decimal>("SELECT assigned_quantity FROM planning.production_plan_line WHERE production_plan_line_id = $1", lineId);

    private Task<int> EmployeeIdAsync() =>
        api.QueryAsync<int>("SELECT employee_id FROM core.employee WHERE employee_no = $1", Erp.Core.Accounts.DevelopmentUsers.For(ErpRoles.Production).EmployeeNo);
}
