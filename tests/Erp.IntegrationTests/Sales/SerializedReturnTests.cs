using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.IntegrationTests.Infrastructure;
using Erp.IntegrationTests.Manufacturing;
using Erp.Manufacturing.Features.Orders;
using Erp.Sales.Features.Adjustments;
using Erp.Sales.Features.Invoices;
using Erp.Sales.Features.Orders;
using Erp.Sales.Features.Payments;
using Erp.Shared.Queries;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Sales;

/// <summary>
/// A customer sends a table back (SAL-17). It has its own serial number, so the return names it (SAL-16): that table goes
/// back in stock, its price is credited, and it can be sold again.
/// </summary>
[Trait("Rule", "SAL-16")]
[Trait("Rule", "SAL-17")]
public sealed class SerializedReturnTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const int Main = 1; // DEPO-ANA
    private static readonly DateOnly Started = new(2026, 12, 1);

    private readonly HttpClient sales = api.LoginAs(ErpRoles.Sales);
    private readonly HttpClient production = api.LoginAs(ErpRoles.Production);
    private readonly HttpClient admin = api.LoginAs(ErpRoles.Admin);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);
    private static string No(string prefix) => $"{prefix}-{EngineeringData.NewCode()}";

    private sealed record Sold(int OrderId, int LineId, int ItemId, int InvoiceId)
    {
        public string Invoice => $"/api/sales-orders/{OrderId}/invoices/{InvoiceId}";
    }

    [Fact]
    [Trait("Rule", "SAL-19")]
    public async Task A_returned_table_is_back_in_stock_credited_refunded_and_sold_again()
    {
        var sold = await SoldAsync(["T-1", "T-2"]);
        await (await sales.PostWithKeyAsync($"{sold.Invoice}/payments", new PaymentInput(No("PAY"), Today, 240m))).ReadAsync<PaymentReceipt>();

        var receipt = await (await ReturnAsync(sold, " T-2 ")).ReadAsync<CreditPostingReceipt>(); // spaces don't matter

        Assert.Equal((100m, 20m, -120m), (receipt.CreditNote.SubtotalAmount, receipt.CreditNote.TaxAmount, receipt.BalanceDue));
        Assert.Equal(1m, await api.StockAsync(Main, sold.ItemId));
        Assert.Equal(["T-2"], await SerialsAsync($"itemId={sold.ItemId}&locationId={Main}&status=IN_STOCK"));
        Assert.Equal(["T-2"], await SerialsAsync($"returnId={Assert.Single(receipt.CreditNote.Returns).ReturnId}"));
        Assert.Equal(["T-1"], await SerialsAsync($"orderLineId={sold.LineId}")); // still with the customer

        var notes = (await sales.GetFromJsonAsync<Paged<CreditNoteView>>($"{sold.Invoice}/credit-notes", Cancel))!;
        Assert.Equal((receipt.CreditNote.CreditNoteId, 1), (Assert.Single(notes.Items).CreditNoteId, notes.Total));
        await (await sales.PostWithKeyAsync($"{sold.Invoice}/refunds", new RefundInput(No("REF"), Today, 120m))).ReadAsync<RefundReceipt>();
        var invoice = (await sales.GetFromJsonAsync<InvoiceView>(sold.Invoice, Cancel))!;
        Assert.Equal((240m, 120m, 240m, 120m, 0m), (invoice.TotalAmount, invoice.CreditedAmount, invoice.PaidAmount, invoice.RefundedAmount, invoice.BalanceDue));
        Assert.Equal((2m, 1m), (Assert.Single(invoice.Lines).Quantity, invoice.Lines[0].ReturnedQuantity));

        // Another customer buys the same table.
        var next = await OrderAsync(sold.ItemId, 1);
        var again = await (await ShipAsync(next.OrderId, next.LineId, "T-2")).ReadAsync<ShipmentDocumentView>();
        Assert.Equal(["T-2"], await SerialsAsync($"shipmentId={again.ShipmentId}"));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task A_refused_return_changes_nothing()
    {
        var sold = await SoldAsync(["T-1", "T-2", "T-3"], ship: 2);

        await RefusedAsync(HttpStatusCode.BadRequest, "serial_numbers_mismatch", 1);
        await RefusedAsync(HttpStatusCode.BadRequest, "serial_numbers_mismatch", 1, "T-1", "T-2");
        await RefusedAsync(HttpStatusCode.BadRequest, "duplicate_serial_number", 2, "T-1", " T-1");
        await RefusedAsync(HttpStatusCode.Conflict, "item_unit_not_with_customer", 1, "T-3"); // never left
        await RefusedAsync(HttpStatusCode.Conflict, "item_unit_not_with_customer", 1, "T-9"); // doesn't exist
        await RefusedAsync(HttpStatusCode.BadRequest, "fractional_quantity", 0.5m, "T-1");

        async Task RefusedAsync(HttpStatusCode status, string code, decimal quantity, params string[] serials)
        {
            using var refused = await ReturnAsync(sold, quantity, serials);
            await refused.AssertProblemAsync(status, code);
            Assert.Equal(1m, await api.StockAsync(Main, sold.ItemId));
            Assert.Equal(["T-1", "T-2"], await SerialsAsync($"orderLineId={sold.LineId}"));
            Assert.Equal(0m, (await sales.GetFromJsonAsync<InvoiceView>(sold.Invoice, Cancel))!.CreditedAmount);
        }
    }

    [Fact]
    public async Task The_same_table_comes_back_once_even_when_two_people_record_it()
    {
        var sold = await SoldAsync(["T-1", "T-2"]);

        var both = await Task.WhenAll(ReturnAsync(sold, "T-1"), ReturnAsync(sold, "T-1"));

        Assert.Single(both, response => response.IsSuccessStatusCode);
        await Assert.Single(both, response => !response.IsSuccessStatusCode).AssertProblemAsync(HttpStatusCode.Conflict, "item_unit_not_with_customer");
        Assert.Equal(1m, await api.StockAsync(Main, sold.ItemId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "SAL-9")]
    public async Task After_a_return_the_rest_of_the_order_still_ships_and_is_invoiced()
    {
        var sold = await SoldAsync(["T-1", "T-2", "T-3"], ship: 2);
        await (await ReturnAsync(sold, "T-1")).ReadAsync<CreditPostingReceipt>();
        await (await ShipAsync(sold.OrderId, sold.LineId, "T-3")).ReadAsync<ShipmentDocumentView>();

        // The order offers exactly what issuing an invoice accepts: the third table, not the one that came back.
        var line = Assert.Single((await sales.GetFromJsonAsync<OrderDetail>($"/api/sales-orders/{sold.OrderId}", Cancel))!.Lines);
        Assert.Equal((1m, true), (line.Progress!.AvailableToInvoiceQuantity, line.Progress.CanInvoice));
        using var tooMuch = await InvoiceAsync(sold.OrderId, sold.LineId, 2);
        await tooMuch.AssertProblemAsync(HttpStatusCode.Conflict, "sales_invoice_over_shipped");
        await (await InvoiceAsync(sold.OrderId, sold.LineId, 1)).ReadAsync<InvoiceView>();
        await api.AssertConsistentAsync();
    }

    [Fact]
    public void A_return_sent_before_serial_numbers_existed_keeps_its_hash()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var old = new { OrderLineId = 7, LocationId = 1, Quantity = 2m };

        Assert.Equal(JsonSerializer.Serialize(old, options), JsonSerializer.Serialize(new ReturnLineInput(7, 1, 2m), options));
        Assert.Contains("\"serialNumbers\":[\"T-1\"]", JsonSerializer.Serialize(new ReturnLineInput(7, 1, 1m, ["T-1"]), options));
    }

    /// <summary>Tables with these serial numbers from production, the first ones shipped on a new order and invoiced.</summary>
    private async Task<Sold> SoldAsync(string[] serials, int? ship = null)
    {
        var factory = await api.ApprovedPlanAsync(admin, production, serializedTables: true);
        await production.CountAsync(Main, factory.Screws.ItemId, 10, new DateOnly(2026, 10, 1));
        await production.CountAsync(Main, factory.Wood.ItemId, 2, new DateOnly(2026, 10, 1));
        var order = await (await production.CreateOrderAsync(factory.LineId, 4)).ReadAsync<ProductionOrderDetails>();
        await (await production.OrderActionAsync(order.ProductionOrderId, "release")).ReadAsync<ProductionOrderDetails>();
        await (await production.OrderActionAsync(order.ProductionOrderId, "start", Started)).ReadAsync<ProductionOrderDetails>();
        await production.IssueAsync(order.ProductionOrderId, factory.Screws.ItemId, 2, Started);
        await production.IssueAsync(order.ProductionOrderId, factory.Wood.ItemId, 0.44m, Started);
        await (await production.PostWithKeyAsync($"/api/production-orders/{order.ProductionOrderId}/receipts",
            new ReceiptRequest(Main, serials.Length, Started.AddDays(4), serials, null))).ReadAsync<ReceiptPosted>();
        var (orderId, lineId) = await OrderAsync(factory.Table.ItemId, serials.Length);
        var shipped = serials[..(ship ?? serials.Length)];
        await (await ShipAsync(orderId, lineId, shipped)).ReadAsync<ShipmentDocumentView>();
        var invoice = await (await InvoiceAsync(orderId, lineId, shipped.Length)).ReadAsync<InvoiceView>();
        return new(orderId, lineId, factory.Table.ItemId, invoice.InvoiceId);
    }

    private async Task<(int OrderId, int LineId)> OrderAsync(int itemId, decimal quantity)
    {
        var line = await api.NewSalesOrderLineAsync(itemId, quantity, orderedOn: Today);
        return (await api.QueryAsync<int>("SELECT order_id FROM sales.sales_order_line WHERE order_line_id = $1", line), line);
    }

    private async Task<HttpResponseMessage> ShipAsync(int orderId, int lineId, params string[] serials) =>
        await ShipmentApi.CompleteAsync(sales, await ShipmentApi.PrepareAsync(sales, orderId, lineId, Main, serials.Length), serials.Length, Today, serials: serials);

    private Task<HttpResponseMessage> InvoiceAsync(int orderId, int lineId, decimal quantity) =>
        sales.PostWithKeyAsync($"/api/sales-orders/{orderId}/invoices", new InvoiceInput(No("INV"), Today, Today.AddDays(30), [new(lineId, quantity)]));

    private Task<HttpResponseMessage> ReturnAsync(Sold sold, params string[] serials) => ReturnAsync(sold, serials.Length, serials);

    private Task<HttpResponseMessage> ReturnAsync(Sold sold, decimal quantity, string[] serials) =>
        sales.PostWithKeyAsync($"{sold.Invoice}/returns", new CustomerReturnInput(No("CN"), Today, "Scratched", [new(sold.LineId, Main, quantity, serials)]));

    private async Task<string[]> SerialsAsync(string query) => // as Sales reads them: the return screen lists them too
        [.. (await sales.GetFromJsonAsync<Paged<ItemUnitDetails>>($"/api/item-units?{query}", Cancel))!.Items.Select(unit => unit.SerialNumber)];
}
