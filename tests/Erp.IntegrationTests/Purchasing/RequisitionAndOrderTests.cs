using System.Net;
using System.Net.Http.Json;
using Erp.IntegrationTests.Infrastructure;
using Erp.Purchasing.Features.Orders;
using Erp.Purchasing.Features.Requisitions;
using Erp.Shared.Contracts.Purchasing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Erp.IntegrationTests.Purchasing.PurchasingData;

namespace Erp.IntegrationTests.Purchasing;

/// <summary>Requisitions and purchase orders: from a department's request to an approved order.</summary>
public sealed class RequisitionAndOrderTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const int PurchasingDepartment = 3; // STN
    private const int PurchasingEmployee = 4; // the purchasing development user

    private readonly PurchasingData data = new(api);

    private Task<HttpResponseMessage> RequestAsync(int itemId, decimal quantity) =>
        data.Purchasing.PostAsJsonAsync("/api/purchase-requisitions",
            new { departmentId = PurchasingDepartment, requiredBy = Today.AddDays(10), lines = new[] { new { itemId, quantity } } }, Cancel);

    private async Task<RequisitionDetails> ApprovedRequisitionAsync(int itemId = Board, decimal quantity = 5)
    {
        var requisition = await (await RequestAsync(itemId, quantity)).ReadAsync<RequisitionDetails>();
        await (await data.Purchasing.PostWithKeyAsync($"/api/purchase-requisitions/{requisition.RequisitionId}/submit", new { })).ReadAsync<RequisitionDetails>();
        return await (await data.Purchasing.PostWithKeyAsync($"/api/purchase-requisitions/{requisition.RequisitionId}/approve", new { })).ReadAsync<RequisitionDetails>();
    }

    [Fact]
    [Trait("Rule", "PUR-3")]
    public async Task A_requisition_becomes_an_approved_order_with_its_approvers()
    {
        var requisition = await ApprovedRequisitionAsync();

        var created = await data.Purchasing.PostWithKeyAsync($"/api/purchase-requisitions/{requisition.RequisitionId}/purchase-orders", new { supplierId = BoardSupplier });
        var order = await created.ReadAsync<OrderDetails>();
        var approved = await (await data.Purchasing.PostWithKeyAsync($"/api/purchase-orders/{order.OrderId}/approve", new { })).ReadAsync<OrderDetails>();
        var closed = await (await data.Purchasing.GetAsync($"/api/purchase-requisitions/{requisition.RequisitionId}", Cancel)).ReadAsync<RequisitionDetails>();

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(("APPROVED", PurchasingEmployee), (requisition.Status, requisition.ApprovedBy));
        Assert.Equal(("APPROVED", PurchasingEmployee), (approved.Status, approved.ApprovedBy));
        Assert.Equal("CLOSED", closed.Status);
        var line = Assert.Single(approved.Lines);
        Assert.Equal((Board, 5m, BoardPrice, requisition.Lines[0].RequisitionLineId), (line.ItemId, line.Quantity, line.UnitPrice, line.RequisitionLineId));
        Assert.Matches(@"^PO-\d{4}-\d{4}$", approved.OrderNo);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-2")]
    public async Task A_requisition_line_is_ordered_once_unless_its_order_is_cancelled()
    {
        var requisition = await ApprovedRequisitionAsync();
        var requisitionLineId = requisition.Lines[0].RequisitionLineId;
        var first = await (await data.Purchasing.PostWithKeyAsync($"/api/purchase-requisitions/{requisition.RequisitionId}/purchase-orders", new { supplierId = BoardSupplier }))
            .ReadAsync<OrderDetails>();
        var orderAgain = () => data.Purchasing.PostAsJsonAsync("/api/purchase-orders",
            new { supplierId = BoardSupplier, expectedOn = Today.AddDays(7), lines = new[] { new { quantity = 5m, requisitionLineId } } }, Cancel);

        var twice = await orderAgain();
        await (await data.Purchasing.PostWithKeyAsync($"/api/purchase-orders/{first.OrderId}/cancel", new { })).ReadAsync<OrderDetails>();
        var afterCancel = await orderAgain();

        await twice.AssertProblemAsync(HttpStatusCode.Conflict, "requisition_line_already_ordered");
        Assert.Equal(HttpStatusCode.Created, afterCancel.StatusCode);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-2")]
    public async Task A_requisition_reopens_when_one_of_its_lines_comes_off_its_last_live_order()
    {
        var requisition = await (await data.Purchasing.PostAsJsonAsync("/api/purchase-requisitions", new
        {
            departmentId = PurchasingDepartment,
            requiredBy = Today.AddDays(10),
            lines = new[] { new { itemId = Board, quantity = 5m }, new { itemId = Board, quantity = 2m } },
        }, Cancel)).ReadAsync<RequisitionDetails>();
        await (await data.Purchasing.PostWithKeyAsync($"/api/purchase-requisitions/{requisition.RequisitionId}/submit", new { })).ReadAsync<RequisitionDetails>();
        await (await data.Purchasing.PostWithKeyAsync($"/api/purchase-requisitions/{requisition.RequisitionId}/approve", new { })).ReadAsync<RequisitionDetails>();
        var second = requisition.Lines[1].RequisitionLineId;
        async Task<string> StatusAsync() =>
            (await (await data.Purchasing.GetAsync($"/api/purchase-requisitions/{requisition.RequisitionId}", Cancel)).ReadAsync<RequisitionDetails>()).Status;
        async Task<OrderDetails> OrderByHandAsync(int requisitionLineId) => await (await data.Purchasing.PostAsJsonAsync("/api/purchase-orders",
            new { supplierId = BoardSupplier, expectedOn = Today.AddDays(7), lines = new[] { new { quantity = 2m, requisitionLineId } } }, Cancel)).ReadAsync<OrderDetails>();

        // Both lines on one draft order, plus a line typed by hand: the requisition is CLOSED.
        var whole = await (await data.Purchasing.PostWithKeyAsync($"/api/purchase-requisitions/{requisition.RequisitionId}/purchase-orders",
            new { supplierId = BoardSupplier })).ReadAsync<OrderDetails>();
        var byHand = await (await data.Purchasing.PostAsJsonAsync($"/api/purchase-orders/{whole.OrderId}/lines", new { itemId = Board, quantity = 1m }, Cancel))
            .ReadAsync<OrderDetails>();
        var closed = await StatusAsync();

        // Removing the hand-typed line leaves every requisition line on a live order: still CLOSED.
        var handLine = byHand.Lines.Single(l => l.RequisitionLineId is null).OrderLineId;
        await (await data.Purchasing.DeleteAsync($"/api/purchase-orders/{whole.OrderId}/lines/{handLine}", Cancel)).ReadAsync<OrderDetails>();
        var stillClosed = await StatusAsync();

        // Removing a requisition line from its only order reopens the requisition; ordering it again closes it.
        var secondLine = whole.Lines.Single(l => l.RequisitionLineId == second).OrderLineId;
        await (await data.Purchasing.DeleteAsync($"/api/purchase-orders/{whole.OrderId}/lines/{secondLine}", Cancel)).ReadAsync<OrderDetails>();
        var afterRemove = await StatusAsync();
        var again = await OrderByHandAsync(second);
        var closedAgain = await StatusAsync();

        // Cancelling that order reopens it again, and so does cancelling the first one.
        await (await data.Purchasing.PostWithKeyAsync($"/api/purchase-orders/{again.OrderId}/cancel", new { })).ReadAsync<OrderDetails>();
        var afterCancel = await StatusAsync();
        var third = await OrderByHandAsync(second);
        await (await data.Purchasing.PostWithKeyAsync($"/api/purchase-orders/{whole.OrderId}/cancel", new { })).ReadAsync<OrderDetails>();
        var afterFirstCancelled = await StatusAsync();
        var orderable = await (await data.Purchasing.PostWithKeyAsync($"/api/purchase-requisitions/{requisition.RequisitionId}/purchase-orders",
            new { supplierId = BoardSupplier })).ReadAsync<OrderDetails>();

        Assert.Equal(("CLOSED", "CLOSED"), (closed, stillClosed));
        Assert.Equal(("APPROVED", "CLOSED"), (afterRemove, closedAgain));
        Assert.Equal(("APPROVED", "APPROVED"), (afterCancel, afterFirstCancelled));
        Assert.Equal(requisition.Lines[0].RequisitionLineId, Assert.Single(orderable.Lines).RequisitionLineId); // only the line not on a live order
        Assert.Equal(second, Assert.Single(third.Lines).RequisitionLineId);
        Assert.Equal("CLOSED", await StatusAsync());
        await api.AssertConsistentAsync();
    }

    [Theory]
    [Trait("Rule", "PUR-2")]
    [InlineData("remove")]
    [InlineData("cancel")]
    public async Task A_requisition_reopens_even_when_another_order_closes_it_at_the_same_moment(string action)
    {
        // R has L1 on draft order X; L2 isn't ordered yet, so R is APPROVED.
        var requisition = await (await data.Purchasing.PostAsJsonAsync("/api/purchase-requisitions", new
        {
            departmentId = PurchasingDepartment,
            requiredBy = Today.AddDays(10),
            lines = new[] { new { itemId = Board, quantity = 5m }, new { itemId = Board, quantity = 2m } },
        }, Cancel)).ReadAsync<RequisitionDetails>();
        await (await data.Purchasing.PostWithKeyAsync($"/api/purchase-requisitions/{requisition.RequisitionId}/submit", new { })).ReadAsync<RequisitionDetails>();
        await (await data.Purchasing.PostWithKeyAsync($"/api/purchase-requisitions/{requisition.RequisitionId}/approve", new { })).ReadAsync<RequisitionDetails>();
        var (first, second) = (requisition.Lines[0].RequisitionLineId, requisition.Lines[1].RequisitionLineId);
        var x = await (await data.Purchasing.PostAsJsonAsync("/api/purchase-orders", new
        {
            supplierId = BoardSupplier,
            expectedOn = Today.AddDays(7),
            lines = new[] { new { quantity = 5m, requisitionLineId = first } },
        }, Cancel)).ReadAsync<OrderDetails>();
        var y = await (await data.CreateOrderAsync(BoardSupplier, Board, 1)).ReadAsync<OrderDetails>();
        var statusBefore = await StatusAsync(requisition.RequisitionId);

        // Someone orders L2 on Y: as AddOrderLine does, they lock R, add the line, see every line of R on a live order
        // (L1 still on X) and close R. They haven't committed yet when L1 comes off X.
        await using var connection = new NpgsqlConnection(api.ConnectionString);
        await connection.OpenAsync(Cancel);
        await using var closing = await connection.BeginTransactionAsync(Cancel);
        async Task RunAsync(string sql, params object[] values)
        {
            await using var command = new NpgsqlCommand(sql, connection, closing);
            foreach (var value in values)
            {
                command.Parameters.Add(new NpgsqlParameter { Value = value });
            }
            await command.ExecuteNonQueryAsync(Cancel);
        }
        await RunAsync("SELECT 1 FROM purchasing.purchase_requisition WHERE requisition_id = $1 FOR NO KEY UPDATE", requisition.RequisitionId);
        await RunAsync(
            """
            INSERT INTO purchasing.purchase_order_line (order_id, line_no, requisition_line_id, item_id, quantity, unit_price)
            VALUES ($1, 2, $2, $3, 2, 1200)
            """, y.OrderId, second, Board);
        await RunAsync("UPDATE purchasing.purchase_requisition SET status = 'CLOSED' WHERE requisition_id = $1", requisition.RequisitionId);

        var offX = action == "remove"
            ? data.Purchasing.DeleteAsync($"/api/purchase-orders/{x.OrderId}/lines/{Assert.Single(x.Lines).OrderLineId}", Cancel)
            : data.Purchasing.PostWithKeyAsync($"/api/purchase-orders/{x.OrderId}/cancel", new { });
        // Let the request get as far as it can: it either waits for R's lock or, without one, finishes.
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!offX.IsCompleted && await api.QueryAsync<long>(
                   "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'") == 0)
        {
            Assert.True(DateTime.UtcNow < deadline, "The request neither finished nor waited for the requisition's lock.");
            await Task.Delay(20, Cancel);
        }
        await closing.CommitAsync(Cancel);
        (await offX).EnsureSuccessStatusCode();

        // L1 is on no live order, so R is APPROVED again, and L1 can be ordered from it.
        Assert.Equal("APPROVED", statusBefore);
        Assert.Equal("APPROVED", await StatusAsync(requisition.RequisitionId));
        var again = await (await data.Purchasing.PostWithKeyAsync($"/api/purchase-requisitions/{requisition.RequisitionId}/purchase-orders",
            new { supplierId = BoardSupplier })).ReadAsync<OrderDetails>();
        Assert.Equal(first, Assert.Single(again.Lines).RequisitionLineId);
        Assert.Equal("CLOSED", await StatusAsync(requisition.RequisitionId));
        await api.AssertConsistentAsync();
    }

    private async Task<string> StatusAsync(int requisitionId) =>
        (await (await data.Purchasing.GetAsync($"/api/purchase-requisitions/{requisitionId}", Cancel)).ReadAsync<RequisitionDetails>()).Status;

    [Fact]
    [Trait("Rule", "PUR-2")]
    public async Task A_requisition_orders_only_the_lines_not_yet_ordered_by_hand()
    {
        var requisition = await (await data.Purchasing.PostAsJsonAsync("/api/purchase-requisitions", new
        {
            departmentId = PurchasingDepartment,
            requiredBy = Today.AddDays(10),
            lines = new[] { new { itemId = Board, quantity = 5m }, new { itemId = Board, quantity = 2m } },
        }, Cancel)).ReadAsync<RequisitionDetails>();
        await (await data.Purchasing.PostWithKeyAsync($"/api/purchase-requisitions/{requisition.RequisitionId}/submit", new { })).ReadAsync<RequisitionDetails>();
        await (await data.Purchasing.PostWithKeyAsync($"/api/purchase-requisitions/{requisition.RequisitionId}/approve", new { })).ReadAsync<RequisitionDetails>();
        var (first, second) = (requisition.Lines[0].RequisitionLineId, requisition.Lines[1].RequisitionLineId);
        var repeated = await data.Purchasing.PostAsJsonAsync("/api/purchase-orders", new
        {
            supplierId = BoardSupplier,
            expectedOn = Today.AddDays(7),
            lines = new[] { new { quantity = 5m, requisitionLineId = first }, new { quantity = 5m, requisitionLineId = first } },
        }, Cancel);
        await (await data.Purchasing.PostAsJsonAsync("/api/purchase-orders",
            new { supplierId = BoardSupplier, expectedOn = Today.AddDays(7), lines = new[] { new { quantity = 5m, requisitionLineId = first } } }, Cancel)).ReadAsync<OrderDetails>();
        var url = $"/api/purchase-requisitions/{requisition.RequisitionId}/purchase-orders";

        var rest = await (await data.Purchasing.PostWithKeyAsync(url, new { supplierId = BoardSupplier })).ReadAsync<OrderDetails>();
        var closed = await (await data.Purchasing.GetAsync($"/api/purchase-requisitions/{requisition.RequisitionId}", Cancel)).ReadAsync<RequisitionDetails>();
        var nothingLeft = await data.Purchasing.PostWithKeyAsync(url, new { supplierId = BoardSupplier });

        await repeated.AssertProblemAsync(HttpStatusCode.BadRequest, "order_requisition_line_repeated");
        Assert.Equal(second, Assert.Single(rest.Lines).RequisitionLineId);
        Assert.Equal("CLOSED", closed.Status);
        await nothingLeft.AssertProblemAsync(HttpStatusCode.Conflict, "requisition_nothing_left_to_order");
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-2")]
    public async Task A_requisitions_lines_can_be_ordered_from_different_suppliers_at_prices_of_their_own()
    {
        const int Screws = 4; // SM-0001, sold by supplier 3 at 90
        const int ScrewSupplier = 3;
        var draft = await (await data.Purchasing.PostAsJsonAsync("/api/purchase-requisitions", new
        {
            departmentId = PurchasingDepartment,
            requiredBy = Today.AddDays(10),
            lines = new[] { new { itemId = Board, quantity = 5m }, new { itemId = Screws, quantity = 2m } },
        }, Cancel)).ReadAsync<RequisitionDetails>();
        await (await data.Purchasing.PostWithKeyAsync($"/api/purchase-requisitions/{draft.RequisitionId}/submit", new { })).ReadAsync<RequisitionDetails>();
        await (await data.Purchasing.PostWithKeyAsync($"/api/purchase-requisitions/{draft.RequisitionId}/approve", new { })).ReadAsync<RequisitionDetails>();
        var (boards, screws) = (draft.Lines[0].RequisitionLineId, draft.Lines[1].RequisitionLineId);
        Task<HttpResponseMessage> OrderAsync(int supplierId, params object[] lines) => data.Purchasing.PostWithKeyAsync(
            $"/api/purchase-requisitions/{draft.RequisitionId}/purchase-orders", new { supplierId, lines });
        async Task<RequisitionDetails> NowAsync() =>
            await (await data.Purchasing.GetAsync($"/api/purchase-requisitions/{draft.RequisitionId}", Cancel)).ReadAsync<RequisitionDetails>();

        var all = await data.Purchasing.PostWithKeyAsync($"/api/purchase-requisitions/{draft.RequisitionId}/purchase-orders", new { supplierId = BoardSupplier });
        var none = await OrderAsync(BoardSupplier);
        var stranger = await OrderAsync(BoardSupplier, new { requisitionLineId = (await ApprovedRequisitionAsync()).Lines[0].RequisitionLineId });
        var boardOrder = await (await OrderAsync(BoardSupplier, new { requisitionLineId = boards })).ReadAsync<OrderDetails>();
        var half = await NowAsync();
        var again = await OrderAsync(ScrewSupplier, new { requisitionLineId = boards, unitPrice = 1000m }, new { requisitionLineId = screws });
        var screwOrder = await (await OrderAsync(ScrewSupplier, new { requisitionLineId = screws, unitPrice = 84.50m })).ReadAsync<OrderDetails>();
        var done = await NowAsync();

        await all.AssertProblemAsync(HttpStatusCode.BadRequest, "purchase_order_price_required"); // this supplier doesn't sell the screws
        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
        await stranger.AssertProblemAsync(HttpStatusCode.NotFound, "requisition_line_not_found");
        await again.AssertProblemAsync(HttpStatusCode.Conflict, "requisition_line_already_ordered");
        Assert.Equal((Board, 5m, BoardPrice), (Assert.Single(boardOrder.Lines).ItemId, boardOrder.Lines[0].Quantity, boardOrder.Lines[0].UnitPrice));
        Assert.Equal((Screws, 2m, 84.50m), (Assert.Single(screwOrder.Lines).ItemId, screwOrder.Lines[0].Quantity, screwOrder.Lines[0].UnitPrice));
        Assert.Equal(("APPROVED", boardOrder.OrderNo, null), (half.Status, half.Lines[0].OrderNo, half.Lines[1].OrderNo));
        Assert.Equal(("CLOSED", screwOrder.OrderId), (done.Status, done.Lines[1].OrderId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-1")]
    public async Task Items_that_are_not_purchasable_or_inactive_are_refused()
    {
        var semiFinished = await RequestAsync(6, 1); // YM-0001 is made, not bought
        var order = await data.CreateOrderAsync(BoardSupplier, 6, 1, 10);
        await api.ExecuteAsync("UPDATE core.item SET is_active = false WHERE item_id = 1");
        var inactive = await RequestAsync(1, 1);

        await semiFinished.AssertProblemAsync(HttpStatusCode.Conflict, "item_not_purchasable");
        await order.AssertProblemAsync(HttpStatusCode.Conflict, "item_not_purchasable");
        await inactive.AssertProblemAsync(HttpStatusCode.Conflict, "purchasing_item_inactive");
    }

    [Fact]
    [Trait("Rule", "PUR-2")]
    public async Task An_order_line_keeps_its_requisition_lines_item()
    {
        var requisition = await ApprovedRequisitionAsync();
        var order = await (await data.CreateOrderAsync(BoardSupplier, Board, 1)).ReadAsync<OrderDetails>();

        var response = await data.Purchasing.PostAsJsonAsync($"/api/purchase-orders/{order.OrderId}/lines",
            new { itemId = 3, quantity = 5, unitPrice = 18, requisitionLineId = requisition.Lines[0].RequisitionLineId }, Cancel);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "order_item_differs_from_requisition");
    }

    [Fact]
    [Trait("Rule", "CORE-3")]
    public async Task A_new_order_refuses_an_inactive_supplier()
    {
        await api.ExecuteAsync("UPDATE core.supplier SET is_active = false WHERE supplier_id = 4");

        var response = await data.CreateOrderAsync(4, Board, 1, 1000);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "purchasing_supplier_inactive");
    }

    [Fact]
    public async Task Changing_a_line_without_a_price_is_refused_and_a_free_line_is_said_so()
    {
        var order = await (await data.CreateOrderAsync(PurchasingData.BoardSupplier, Board, 2, 100)).ReadAsync<OrderDetails>();
        var line = $"/api/purchase-orders/{order.OrderId}/lines/{order.Lines[0].OrderLineId}";

        var noPrice = await data.Purchasing.PutAsJsonAsync(line, new { quantity = 3 }, Cancel);
        var kept = await api.QueryAsync<decimal>("SELECT unit_price FROM purchasing.purchase_order_line WHERE order_line_id = $1", order.Lines[0].OrderLineId);
        var free = await data.Purchasing.PutAsJsonAsync(line, new { quantity = 3, unitPrice = 0 }, Cancel);

        Assert.Equal(HttpStatusCode.BadRequest, noPrice.StatusCode);
        Assert.Equal(100m, kept);
        Assert.Equal(0m, (await free.ReadAsync<OrderDetails>()).Lines[0].UnitPrice);
    }

    [Fact]
    [Trait("Rule", "PUR-17")]
    public async Task An_approved_order_can_no_longer_be_edited()
    {
        var order = await data.ApprovedOrderAsync();

        var change = await data.Purchasing.PutAsJsonAsync($"/api/purchase-orders/{order.OrderId}/lines/{order.Lines[0].OrderLineId}", new { quantity = 1, unitPrice = 1 }, Cancel);
        var add = await data.Purchasing.PostAsJsonAsync($"/api/purchase-orders/{order.OrderId}/lines", new { itemId = Board, quantity = 1 }, Cancel);
        var remove = await data.Purchasing.DeleteAsync($"/api/purchase-orders/{order.OrderId}/lines/{order.Lines[0].OrderLineId}", Cancel);

        await change.AssertProblemAsync(HttpStatusCode.Conflict, "purchase_order_not_draft");
        await add.AssertProblemAsync(HttpStatusCode.Conflict, "purchase_order_not_draft");
        await remove.AssertProblemAsync(HttpStatusCode.Conflict, "purchase_order_not_draft");
    }

    [Fact]
    public async Task Only_submitted_requisitions_are_approved_and_only_purchasing_writes()
    {
        var requisition = await (await RequestAsync(Board, 2)).ReadAsync<RequisitionDetails>();

        var early = await data.Purchasing.PostWithKeyAsync($"/api/purchase-requisitions/{requisition.RequisitionId}/approve", new { });
        var sales = await api.LoginAs(Erp.Shared.Users.ErpRoles.Sales).PostWithKeyAsync($"/api/purchase-requisitions/{requisition.RequisitionId}/submit", new { });

        await early.AssertProblemAsync(HttpStatusCode.Conflict, "requisition_not_submitted");
        Assert.Equal(HttpStatusCode.Forbidden, sales.StatusCode);
    }

    [Fact]
    public void Purchasing_serves_the_requisition_contract_instead_of_the_stand_in()
    {
        using var scope = api.Services.CreateScope();
        Assert.Equal("RequisitionService", scope.ServiceProvider.GetRequiredService<IRequisitionService>().GetType().Name);
    }

    [Fact]
    [Trait("Rule", "PUR-2")]
    public async Task Ordering_a_line_by_hand_while_the_whole_requisition_is_ordered_neither_deadlocks_nor_orders_twice()
    {
        var requisitions = new List<RequisitionDetails>();
        for (var i = 0; i < 16; i++)
        {
            requisitions.Add(await ApprovedRequisitionAsync());
        }

        // Each requisition twice: once by hand, line by line, and once as a whole.
        var responses = await Http.ParallelAsync(requisitions.Count * 2, n =>
        {
            var requisition = requisitions[(n - 1) / 2];
            return n % 2 == 0
                ? data.Purchasing.PostAsJsonAsync("/api/purchase-orders", new
                {
                    supplierId = BoardSupplier,
                    expectedOn = Today.AddDays(7),
                    lines = new[] { new { quantity = 5m, requisitionLineId = requisition.Lines[0].RequisitionLineId } },
                }, Cancel)
                : data.Purchasing.PostWithKeyAsync($"/api/purchase-requisitions/{requisition.RequisitionId}/purchase-orders", new { supplierId = BoardSupplier });
        });

        Assert.All(responses, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.Conflict }));
        Assert.Equal(requisitions.Count, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(0L, await api.QueryAsync<long>(
            """
            SELECT count(*) FROM (SELECT l.requisition_line_id FROM purchasing.purchase_order_line l
                                  JOIN purchasing.purchase_order o ON o.order_id = l.order_id
                                  WHERE l.requisition_line_id = ANY($1) AND o.status <> 'CANCELLED'
                                  GROUP BY l.requisition_line_id HAVING count(*) > 1) twice
            """, requisitions.Select(r => r.Lines[0].RequisitionLineId).ToArray()));
        await api.AssertConsistentAsync();
    }
}
