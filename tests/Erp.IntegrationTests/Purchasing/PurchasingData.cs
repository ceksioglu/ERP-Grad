using System.Net.Http.Json;
using Erp.IntegrationTests.Infrastructure;
using Erp.Inventory.Features.Locations;
using Erp.Purchasing.Features.Invoices;
using Erp.Purchasing.Features.Orders;
using Erp.Purchasing.Features.Receipts;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Purchasing;

/// <summary>
/// Test data for the Purchasing tests, made through the API so it passes the same rules as real data.
/// Sample price lists: supplier 2 sells item 2 (HM-0002, pieces) at 1200 TRY, supplier 3 sells item 4 (SM-0001,
/// packs) at 90 and item 5 (SM-0002, litres) at 200, supplier 6 sells item 3 (BL-0001, pieces) at 18.
/// </summary>
internal sealed class PurchasingData(ErpApi api)
{
    public const int Board = 2; // HM-0002, PIECE, from supplier 2 at 1200
    public const int BoardSupplier = 2;
    public const decimal BoardPrice = 1200m;

    public readonly HttpClient Purchasing = api.LoginAs(ErpRoles.Purchasing);
    public readonly HttpClient Admin = api.LoginAs(ErpRoles.Admin);

    public static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    /// <summary>A new, empty stock location, so a test can count exactly what its receipts put there.</summary>
    public async Task<int> NewLocationAsync() =>
        (await (await Admin.PostAsJsonAsync("/api/stock-locations", new LocationRequest($"P-{Random.Shared.Next(100_000_000):D8}", "Purchasing test", "WAREHOUSE"), Cancel))
            .ReadAsync<LocationDetails>()).LocationId;

    public Task<HttpResponseMessage> CreateOrderAsync(int supplierId, int itemId, decimal quantity, decimal? unitPrice = null) =>
        Purchasing.PostAsJsonAsync("/api/purchase-orders",
            new { supplierId, expectedOn = Today.AddDays(7), lines = new[] { new { itemId, quantity, unitPrice } } }, Cancel);

    /// <summary>An approved order with one line.</summary>
    public async Task<OrderDetails> ApprovedOrderAsync(int supplierId = BoardSupplier, int itemId = Board, decimal quantity = 10, decimal? unitPrice = null)
    {
        var order = await (await CreateOrderAsync(supplierId, itemId, quantity, unitPrice)).ReadAsync<OrderDetails>();
        return await (await Purchasing.PostWithKeyAsync($"/api/purchase-orders/{order.OrderId}/approve", new { })).ReadAsync<OrderDetails>();
    }

    public Task<HttpResponseMessage> ReceiveAsync(
        int orderId, int locationId, int orderLineId, decimal accepted, decimal rejected = 0, string? reason = null, DateOnly? receivedOn = null, Guid? key = null) =>
        Purchasing.PostWithKeyAsync($"/api/purchase-orders/{orderId}/receipts", new
        {
            locationId,
            deliveryNoteNo = "IRS-TEST",
            receivedOn,
            lines = new[] { new { orderLineId, acceptedQuantity = accepted, rejectedQuantity = rejected, rejectionReason = reason } },
        }, key);

    /// <summary>An approved order of <paramref name="quantity"/> boards, all received and accepted at a new location.</summary>
    public async Task<(OrderDetails Order, ReceiptDetails Receipt, int Location)> ReceivedOrderAsync(decimal quantity = 10, decimal? unitPrice = null)
    {
        var order = await ApprovedOrderAsync(quantity: quantity, unitPrice: unitPrice);
        var location = await NewLocationAsync();
        var receipt = await (await ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, quantity)).ReadAsync<ReceiptDetails>();
        return (order, receipt, location);
    }

    public Task<HttpResponseMessage> RecordInvoiceAsync(int orderId, object[]? lines = null, DateOnly? issuedOn = null) =>
        Purchasing.PostWithKeyAsync("/api/supplier-invoices",
            new { orderId, invoiceNo = $"INV-{Guid.NewGuid():N}"[..20], issuedOn = issuedOn ?? Today, lines });

    /// <summary>An approved invoice billing the whole receipt line at the order price, 20% tax.</summary>
    public async Task<InvoiceDetails> ApprovedInvoiceAsync(ReceiptDetails receipt)
    {
        var line = receipt.Lines[0];
        var invoice = await (await RecordInvoiceAsync(receipt.OrderId, [new { receiptLineId = line.ReceiptLineId, quantity = line.AcceptedQuantity }]))
            .ReadAsync<InvoiceDetails>();
        return await (await Purchasing.PostWithKeyAsync($"/api/supplier-invoices/{invoice.InvoiceId}/approve", new { })).ReadAsync<InvoiceDetails>();
    }

    public Task<HttpResponseMessage> PayAsync(int invoiceId, decimal amount, int supplierId = BoardSupplier, DateOnly? paidOn = null, string type = "PAYMENT", decimal? paymentAmount = null) =>
        Purchasing.PostWithKeyAsync("/api/supplier-payments", new
        {
            supplierId,
            paymentType = type,
            paidOn = paidOn ?? Today,
            paymentMethod = "EFT",
            currencyCode = "TRY",
            amount = paymentAmount ?? amount,
            allocations = new[] { new { invoiceId, amount } },
        });

    public Task<decimal> StockAsync(int location, int item = Board) => api.QueryAsync<decimal>(
        "SELECT coalesce(sum(quantity_on_hand), 0) FROM inventory.stock_balance WHERE location_id = $1 AND item_id = $2", location, item);
}
