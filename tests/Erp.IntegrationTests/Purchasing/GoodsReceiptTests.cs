using System.Net;
using Erp.IntegrationTests.Infrastructure;
using Erp.Purchasing.Features.Orders;
using Erp.Purchasing.Features.Receipts;
using Erp.Shared.Commands;
using static Erp.IntegrationTests.Purchasing.PurchasingData;

namespace Erp.IntegrationTests.Purchasing;

/// <summary>
/// Goods receipts: accepted goods enter stock through IStockPosting, rejected goods never do. Each test receives into
/// its own new location, so the stock there is exactly what its receipts put in.
/// </summary>
public sealed class GoodsReceiptTests(ErpApi api) : IClassFixture<ErpApi>
{
    private readonly PurchasingData data = new(api);

    private Task<long> MovementsAsync() => api.QueryAsync<long>("SELECT count(*) FROM inventory.stock_movement");

    [Fact]
    [Trait("Rule", "PUR-8")]
    public async Task A_partial_receipt_puts_only_the_accepted_goods_in_stock()
    {
        var order = await data.ApprovedOrderAsync(quantity: 10);
        var location = await data.NewLocationAsync();

        var receipt = await (await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 6, 2, "Broken edge")).ReadAsync<ReceiptDetails>();
        var after = await (await data.Purchasing.GetAsync($"/api/purchase-orders/{order.OrderId}", Cancel)).ReadAsync<OrderDetails>();

        var line = Assert.Single(receipt.Lines);
        Assert.Equal((6m, 2m, "Broken edge"), (line.AcceptedQuantity, line.RejectedQuantity, line.RejectionReason));
        Assert.NotNull(line.MovementId);
        Assert.Equal(6m, await data.StockAsync(location));
        Assert.Equal(("RECEIPT", 6m), (
            await api.QueryAsync<string>("SELECT movement_type FROM inventory.stock_movement WHERE movement_id = $1", line.MovementId!.Value),
            await api.QueryAsync<decimal>("SELECT quantity FROM inventory.stock_movement WHERE movement_id = $1", line.MovementId!.Value)));
        Assert.Equal((6m, 4m, "APPROVED"), (after.Lines[0].ReceivedQuantity, after.Lines[0].OpenQuantity, after.Status));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-8")]
    public async Task Fully_rejected_goods_post_no_movement()
    {
        var order = await data.ApprovedOrderAsync(quantity: 3);
        var location = await data.NewLocationAsync();
        var movements = await MovementsAsync();

        var receipt = await (await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 0, 3, "Wrong size")).ReadAsync<ReceiptDetails>();

        Assert.Null(receipt.Lines[0].MovementId);
        Assert.Equal(movements, await MovementsAsync());
        Assert.Equal(0m, await data.StockAsync(location));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-8")]
    public async Task A_retried_receipt_with_the_same_key_posts_once()
    {
        var order = await data.ApprovedOrderAsync(quantity: 10);
        var location = await data.NewLocationAsync();
        var key = Guid.NewGuid();

        var first = await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 4, key: key);
        var retry = await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 4, key: key);

        Assert.Equal((await first.ReadAsync<ReceiptDetails>()).ReceiptId, (await retry.ReadAsync<ReceiptDetails>()).ReceiptId);
        Assert.Equal("true", retry.Headers.GetValues(IdempotencyKey.ReplayedHeaderName).Single());
        Assert.Equal(4m, await data.StockAsync(location));
        // What the goods receipt screen relies on when its first answer is lost or unreadable: one receipt, one movement.
        Assert.Equal(1L, await api.QueryAsync<long>("SELECT count(*) FROM purchasing.goods_receipt WHERE order_id = $1", order.OrderId));
        Assert.Equal(1L, await api.QueryAsync<long>("SELECT count(*) FROM inventory.stock_movement WHERE location_id = $1", location));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-6")]
    public async Task Rejected_goods_need_a_reason_and_a_line_needs_goods()
    {
        var order = await data.ApprovedOrderAsync();
        var location = await data.NewLocationAsync();

        var noReason = await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 1, 1);
        var empty = await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 0, 0);

        await noReason.AssertProblemAsync(HttpStatusCode.BadRequest, "rejection_reason_required");
        await empty.AssertProblemAsync(HttpStatusCode.BadRequest, "receipt_line_empty");
        Assert.Equal(0m, await data.StockAsync(location));
    }

    [Fact]
    [Trait("Rule", "PUR-7")]
    public async Task More_than_was_ordered_is_refused()
    {
        var order = await data.ApprovedOrderAsync(quantity: 5);
        var location = await data.NewLocationAsync();
        await (await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 3)).ReadAsync<ReceiptDetails>();

        var response = await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 3);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "receipt_exceeds_ordered");
        Assert.Equal(3m, await data.StockAsync(location));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-7")]
    public async Task Twenty_simultaneous_receipts_accept_only_what_was_ordered()
    {
        var order = await data.ApprovedOrderAsync(quantity: 5);
        var location = await data.NewLocationAsync();

        var responses = await Http.ParallelAsync(20, _ => data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 1));

        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.Created), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        Assert.Equal(5m, await data.StockAsync(location));
        Assert.Equal("CLOSED", (await (await data.Purchasing.GetAsync($"/api/purchase-orders/{order.OrderId}", Cancel)).ReadAsync<OrderDetails>()).Status);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-5")]
    public async Task Goods_are_received_only_on_open_orders_and_not_before_the_order_date()
    {
        var draft = await (await data.CreateOrderAsync(BoardSupplier, Board, 2)).ReadAsync<OrderDetails>();
        var cancelled = await data.ApprovedOrderAsync(quantity: 2);
        await (await data.Purchasing.PostWithKeyAsync($"/api/purchase-orders/{cancelled.OrderId}/cancel", new { })).ReadAsync<OrderDetails>();
        var open = await data.ApprovedOrderAsync(quantity: 2);
        var location = await data.NewLocationAsync();

        var onDraft = await data.ReceiveAsync(draft.OrderId, location, draft.Lines[0].OrderLineId, 1);
        var onCancelled = await data.ReceiveAsync(cancelled.OrderId, location, cancelled.Lines[0].OrderLineId, 1);
        var early = await data.ReceiveAsync(open.OrderId, location, open.Lines[0].OrderLineId, 1, receivedOn: open.OrderedOn.AddDays(-1));
        var future = await data.ReceiveAsync(open.OrderId, location, open.Lines[0].OrderLineId, 1, receivedOn: Today.AddDays(1));

        await onDraft.AssertProblemAsync(HttpStatusCode.Conflict, "purchase_order_not_open");
        await onCancelled.AssertProblemAsync(HttpStatusCode.Conflict, "purchase_order_not_open");
        await early.AssertProblemAsync(HttpStatusCode.Conflict, "receipt_before_order_date");
        await future.AssertProblemAsync(HttpStatusCode.BadRequest, "posting_date_in_future");
        Assert.Equal(0m, await data.StockAsync(location));
    }

    [Fact]
    [Trait("Rule", "PUR-1")]
    public async Task An_item_deactivated_after_ordering_is_not_received()
    {
        var order = await data.ApprovedOrderAsync(supplierId: 3, itemId: 5, quantity: 4); // SM-0002, litres, only this test
        await api.ExecuteAsync("UPDATE core.item SET is_active = false WHERE item_id = 5");
        var location = await data.NewLocationAsync();

        var response = await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 4);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "purchasing_item_inactive");
        Assert.Equal(0m, await data.StockAsync(location, 5));
    }

    [Fact]
    public async Task An_order_with_receipts_is_closed_rather_than_cancelled()
    {
        var order = await data.ApprovedOrderAsync(quantity: 4);
        var location = await data.NewLocationAsync();
        await (await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 1)).ReadAsync<ReceiptDetails>();

        var cancel = await data.Purchasing.PostWithKeyAsync($"/api/purchase-orders/{order.OrderId}/cancel", new { });
        var close = await data.Purchasing.PostWithKeyAsync($"/api/purchase-orders/{order.OrderId}/close", new { });

        await cancel.AssertProblemAsync(HttpStatusCode.Conflict, "purchase_order_has_receipts");
        Assert.Equal("CLOSED", (await close.ReadAsync<OrderDetails>()).Status);
    }

    [Fact]
    [Trait("Rule", "CORE-2")]
    public async Task The_inspector_is_an_active_employee()
    {
        var order = await data.ApprovedOrderAsync(quantity: 2);
        var location = await data.NewLocationAsync();
        var inactive = await api.QueryAsync<int>(
            "SELECT max(employee_id) FROM core.employee e WHERE NOT EXISTS (SELECT 1 FROM auth.\"user\" u WHERE u.employee_id = e.employee_id)");
        await api.ExecuteAsync("UPDATE hr.employment SET status = 'SUSPENDED' WHERE employee_id = $1 AND status = 'ACTIVE'", inactive);
        await api.ExecuteAsync("UPDATE core.employee SET is_active = false WHERE employee_id = $1", inactive);
        Task<HttpResponseMessage> ReceiveAsync(int inspectedBy) => data.Purchasing.PostWithKeyAsync($"/api/purchase-orders/{order.OrderId}/receipts", new
        {
            locationId = location,
            deliveryNoteNo = "IRS-TEST",
            inspectedBy,
            lines = new[] { new { orderLineId = order.Lines[0].OrderLineId, acceptedQuantity = 1m } },
        });

        await (await ReceiveAsync(inactive)).AssertProblemAsync(HttpStatusCode.Conflict, "receipt_inspector_not_active");
        await (await ReceiveAsync(999_999)).AssertProblemAsync(HttpStatusCode.Conflict, "receipt_inspector_not_active");
        Assert.Equal(0m, await data.StockAsync(location));
    }

    [Fact]
    [Trait("Rule", "PUR-8")]
    public async Task The_receipt_report_shows_a_new_receipt_by_its_id_with_the_stock_it_posted()
    {
        var order = await data.ApprovedOrderAsync(quantity: 10);
        var location = await data.NewLocationAsync();
        var receipt = await (await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 6, 2, "Broken edge")).ReadAsync<ReceiptDetails>();
        await (await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 1)).ReadAsync<ReceiptDetails>();

        var byId = await (await data.Purchasing.GetAsync($"/api/goods-receipts/report?receiptId={receipt.ReceiptId}", Cancel))
            .ReadAsync<List<ReceiptReportRow>>();
        var today = await (await data.Purchasing.GetAsync($"/api/goods-receipts/report?from={Today:yyyy-MM-dd}&to={Today:yyyy-MM-dd}", Cancel))
            .ReadAsync<List<ReceiptReportRow>>();
        var future = await (await data.Purchasing.GetAsync($"/api/goods-receipts/report?from={Today.AddDays(1):yyyy-MM-dd}", Cancel))
            .ReadAsync<List<ReceiptReportRow>>();

        var row = Assert.Single(byId);
        Assert.Equal((receipt.ReceiptId, receipt.ReceiptNo, order.OrderNo, "HM-0002", "IRS-TEST"), (row.ReceiptId, row.ReceiptNo, row.OrderNo, row.ItemCode, row.DeliveryNoteNo));
        Assert.Equal((6m, 2m, "Broken edge", 6m, receipt.Lines[0].MovementId), (row.AcceptedQuantity, row.RejectedQuantity, row.RejectionReason, row.StockQuantityPosted, row.MovementId));
        var orderNow = await (await data.Purchasing.GetAsync($"/api/purchase-orders/{order.OrderId}", Cancel)).ReadAsync<OrderDetails>();
        Assert.Equal((orderNow.Status, orderNow.StatusLabel), (row.OrderStatus, row.OrderStatusLabel)); // the label, as the order shows it
        Assert.NotEqual(row.OrderStatus, row.OrderStatusLabel);
        Assert.Contains(today, r => r.ReceiptId == receipt.ReceiptId);
        Assert.True(today.Count >= 2);
        Assert.Empty(future);
    }
}
