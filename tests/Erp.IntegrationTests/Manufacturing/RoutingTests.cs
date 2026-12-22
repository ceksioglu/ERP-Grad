using System.Net;
using System.Net.Http.Json;
using Erp.IntegrationTests.Infrastructure;
using Erp.Manufacturing.Features.Orders;
using Erp.Manufacturing.Features.Routings;
using Erp.Shared.Queries;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Manufacturing;

/// <summary>Routings: drafts, operations, revisions, approval and retirement. An item has at most one approved routing.</summary>
public sealed class RoutingTests(ErpApi api) : IClassFixture<ErpApi>
{
    private readonly HttpClient production = api.LoginAs(ErpRoles.Production);
    private readonly HttpClient admin = api.LoginAs(ErpRoles.Admin);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private Task<int> SampleWorkCenterAsync(string code) =>
        api.QueryAsync<int>("SELECT work_center_id FROM engineering.work_center WHERE work_center_code = $1", code);

    [Fact]
    public async Task Production_drafts_a_routing_and_approves_it()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var cutting = await SampleWorkCenterAsync("WC-KESIM");
        var assembly = await SampleWorkCenterAsync("WC-MONTAJ");

        var created = await production.PostAsJsonAsync("/api/routings", new NewRoutingRequest(table.ItemId), Cancel);
        var draft = await created.ReadAsync<RoutingDetails>();
        await (await production.AddOperationAsync(draft.RoutingId, cutting)).ReadAsync<RoutingDetails>(); // 10
        await (await production.AddOperationAsync(draft.RoutingId, assembly)).ReadAsync<RoutingDetails>(); // 20
        var withOperations = await (await production.PostAsJsonAsync($"/api/routings/{draft.RoutingId}/operations",
            new OperationRequest(15, "Sand", cutting, 0, 2), Cancel)).ReadAsync<RoutingDetails>();
        var approved = await (await production.ApproveRoutingAsync(draft.RoutingId)).ReadAsync<RoutingDetails>();

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal($"/api/routings/{draft.RoutingId}", created.Headers.Location?.AbsolutePath);
        Assert.Equal(("A", "DRAFT", "Draft"), (draft.Revision, draft.Status, draft.StatusLabel));
        Assert.Equal(
            [(10, "WC-KESIM"), (15, "WC-KESIM"), (20, "WC-MONTAJ")],
            withOperations.Operations.Select(operation => (operation.OperationNo, operation.WorkCenterCode)));
        Assert.Equal((15m, 4.5m), (withOperations.Operations[0].SetupMinutes, withOperations.Operations[0].RunMinutesPerUnit));
        Assert.Equal(("APPROVED", "Approved"), (approved.Status, approved.StatusLabel));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-1")]
    public async Task Routing_for_a_non_manufacturable_item_is_rejected()
    {
        var bought = await admin.NewItemAsync(manufacturable: false);

        var response = await production.PostAsJsonAsync("/api/routings", new NewRoutingRequest(bought.ItemId), Cancel);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "item_not_manufacturable");
    }

    [Fact]
    public async Task An_approved_routing_cannot_be_edited()
    {
        var cutting = await SampleWorkCenterAsync("WC-KESIM");
        var routing = await production.RoutingAsync((await admin.NewItemAsync()).ItemId, [cutting], approve: true);
        var operation = routing.Operations.Single();

        HttpResponseMessage[] responses =
        [
            await production.AddOperationAsync(routing.RoutingId, cutting),
            await production.PutAsJsonAsync($"/api/routings/{routing.RoutingId}/operations/{operation.RoutingOperationId}",
                new OperationRequest(null, "Saw", cutting, 0, 1), Cancel),
            await production.DeleteAsync($"/api/routings/{routing.RoutingId}/operations/{operation.RoutingOperationId}", Cancel),
            await production.DeleteAsync($"/api/routings/{routing.RoutingId}", Cancel),
            await production.ApproveRoutingAsync(routing.RoutingId),
        ];

        foreach (var response in responses)
        {
            await response.AssertProblemAsync(HttpStatusCode.Conflict, "routing_not_draft");
        }
        Assert.Equivalent(routing, await production.GetRoutingAsync(routing.RoutingId), strict: true);
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task A_new_revision_copies_the_operations_and_approving_it_retires_the_earlier_one()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var a = await production.RoutingAsync(table.ItemId, [await SampleWorkCenterAsync("WC-KESIM"), await SampleWorkCenterAsync("WC-BOYA")], approve: true);

        var copied = await production.PostAsync($"/api/routings/{a.RoutingId}/revisions", null, Cancel);
        var b = await copied.ReadAsync<RoutingDetails>();
        var approved = await (await production.ApproveRoutingAsync(b.RoutingId)).ReadAsync<RoutingDetails>();
        var approvedList = await production.GetFromJsonAsync<Paged<RoutingSummary>>($"/api/routings?itemId={table.ItemId}&status=APPROVED", Cancel);

        Assert.Equal(HttpStatusCode.Created, copied.StatusCode);
        Assert.Equal(("B", "DRAFT"), (b.Revision, b.Status));
        Assert.Equal(Steps(a), Steps(b));
        Assert.Equal("APPROVED", approved.Status);
        Assert.Equal("OBSOLETE", (await production.GetRoutingAsync(a.RoutingId)).Status);
        Assert.Equal([b.RoutingId], approvedList!.Items.Select(routing => routing.RoutingId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Approvals_at_once_leave_one_approved_routing()
    {
        var table = await admin.NewItemAsync(consumable: false);
        var cutting = await SampleWorkCenterAsync("WC-KESIM");
        var drafts = new[]
        {
            await production.RoutingAsync(table.ItemId, [cutting]),
            await production.RoutingAsync(table.ItemId, [cutting]),
            await production.RoutingAsync(table.ItemId, [cutting]),
        };

        var responses = await Http.ParallelAsync(drafts.Length, number => production.ApproveRoutingAsync(drafts[number - 1].RoutingId));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        Assert.Equal(1L, await api.QueryAsync<long>("SELECT count(*) FROM engineering.routing WHERE item_id = $1 AND status = 'APPROVED'", table.ItemId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Approval_needs_an_operation_and_operation_numbers_are_unique()
    {
        var cutting = await SampleWorkCenterAsync("WC-KESIM");
        var empty = await production.NewRoutingAsync((await admin.NewItemAsync()).ItemId);
        var routing = await production.RoutingAsync((await admin.NewItemAsync()).ItemId, [cutting]);

        var approveEmpty = await production.ApproveRoutingAsync(empty.RoutingId);
        var sameNumber = await production.AddOperationAsync(routing.RoutingId, cutting, operationNo: 10);
        var unknownWorkCenter = await production.AddOperationAsync(routing.RoutingId, 999_999);

        await approveEmpty.AssertProblemAsync(HttpStatusCode.Conflict, "routing_has_no_operations");
        await sameNumber.AssertProblemAsync(HttpStatusCode.Conflict, "operation_no_taken");
        await unknownWorkCenter.AssertProblemAsync(HttpStatusCode.BadRequest, "unknown_work_center");
        Assert.Single((await production.GetRoutingAsync(routing.RoutingId)).Operations);
    }

    [Fact]
    public async Task A_draft_is_deleted_with_its_operations()
    {
        var routing = await production.RoutingAsync((await admin.NewItemAsync()).ItemId, [await SampleWorkCenterAsync("WC-KESIM")]);

        var response = await production.DeleteAsync($"/api/routings/{routing.RoutingId}", Cancel);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await (await production.GetAsync($"/api/routings/{routing.RoutingId}", Cancel)).AssertProblemAsync(HttpStatusCode.NotFound, "routing_not_found");
        Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM engineering.routing_operation WHERE routing_id = $1", routing.RoutingId));
        await api.AssertConsistentAsync();
    }

    // MFG-9: an order is created with the item's approved routing and copies its operations, so the routing can be replaced
    // or retired while the order is unfinished. MFG-9 itself is tested with production orders (M3).

    [Fact]
    [Trait("Rule", "MFG-9")]
    public async Task A_new_revision_is_approved_while_an_unfinished_order_uses_the_earlier_one()
    {
        // Sample data: production order UE-2026-0004 is PLANNED and uses revision A of MM-0002's routing.
        var a = await SampleRoutingAsync("MM-0002");
        var b = await (await production.PostAsync($"/api/routings/{a}/revisions", null, Cancel)).ReadAsync<RoutingDetails>();
        var order = await api.QueryAsync<int>("SELECT production_order_id FROM production.production_order WHERE order_no = 'UE-2026-0004'");
        var before = await production.GetAsync($"/api/production-orders/{order}", Cancel);

        var approved = await (await production.ApproveRoutingAsync(b.RoutingId)).ReadAsync<RoutingDetails>();

        Assert.Equal(("APPROVED", "OBSOLETE"), (approved.Status, (await production.GetRoutingAsync(a)).Status));
        Assert.Equal(await before.Content.ReadAsStringAsync(Cancel), await (await production.GetAsync($"/api/production-orders/{order}", Cancel)).Content.ReadAsStringAsync(Cancel));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "MFG-9")]
    public async Task An_order_in_progress_runs_its_operations_after_its_routing_is_retired()
    {
        var factory = await api.ApprovedPlanAsync(admin, production);
        var started = await production.StartedOrderAsync(factory, 4, new DateOnly(2026, 11, 2));
        var routing = await api.QueryAsync<int>("SELECT routing_id FROM production.production_order WHERE production_order_id = $1", started.ProductionOrderId);

        var retired = await (await production.MakeRoutingObsoleteAsync(routing)).ReadAsync<RoutingDetails>();
        var operations = (await production.GetFromJsonAsync<ProductionOrderDetails>(
            $"/api/production-orders/{started.ProductionOrderId}", Cancel))!.Operations;
        var cutting = await production.PostWithKeyAsync($"/api/production-orders/{started.ProductionOrderId}/operations/{operations[0].OrderOperationId}/start", new { });

        Assert.Equal("OBSOLETE", retired.Status);
        Assert.Equal(["WC-KESIM", "WC-MONTAJ"], operations.Select(operation => operation.WorkCenterCode));
        Assert.Equal("IN_PROGRESS", (await cutting.ReadAsync<ProductionOrderDetails>()).Operations[0].Status);
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task An_approved_routing_is_retired_once()
    {
        var a = await SampleRoutingAsync("YM-0001");

        var retired = await (await production.MakeRoutingObsoleteAsync(a)).ReadAsync<RoutingDetails>();
        var again = await production.MakeRoutingObsoleteAsync(a);

        Assert.Equal(("OBSOLETE", "Obsolete"), (retired.Status, retired.StatusLabel));
        await again.AssertProblemAsync(HttpStatusCode.Conflict, "routing_not_approved");
        await api.AssertConsistentAsync();
    }

    [Theory]
    [InlineData(ErpRoles.Sales)]
    [InlineData(ErpRoles.HR)]
    public async Task Only_production_and_admins_write_routings(string role)
    {
        var table = await admin.NewItemAsync(consumable: false);
        var client = api.LoginAs(role);

        var write = await client.PostAsJsonAsync("/api/routings", new NewRoutingRequest(table.ItemId), Cancel);
        var read = await client.GetAsync($"/api/routings?itemId={table.ItemId}", Cancel);
        var byAdmin = await admin.NewRoutingAsync(table.ItemId);

        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal("DRAFT", byAdmin.Status);
    }

    private static IEnumerable<(int, string, int, decimal, decimal)> Steps(RoutingDetails routing) =>
        routing.Operations.Select(operation => (operation.OperationNo, operation.OperationName, operation.WorkCenterId, operation.SetupMinutes, operation.RunMinutesPerUnit));

    private Task<int> SampleRoutingAsync(string itemCode) =>
        api.QueryAsync<int>("SELECT routing_id FROM engineering.routing JOIN core.item USING (item_id) WHERE item_code = $1 AND revision = 'A'", itemCode);
}
