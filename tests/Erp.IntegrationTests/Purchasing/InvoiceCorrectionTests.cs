using System.Net;
using System.Net.Http.Json;
using Erp.IntegrationTests.Infrastructure;
using Erp.Purchasing.Features.Invoices;
using Erp.Purchasing.Features.Orders;
using Erp.Purchasing.Features.Receipts;
using Erp.Purchasing.Features.Returns;
using static Erp.IntegrationTests.Purchasing.PurchasingData;

namespace Erp.IntegrationTests.Purchasing;

/// <summary>
/// Putting a supplier invoice right: a credit note for a price that was too high, recording it again under its own number
/// after a mistake, and what can't change any more.
/// </summary>
public sealed class InvoiceCorrectionTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const decimal TooHigh = BoardPrice + 100;

    private readonly PurchasingData data = new(api);

    private static string NewNo(string name) => $"{name}-{Guid.NewGuid():N}"[..20];

    private Task<HttpResponseMessage> RecordAsync(ReceiptDetails receipt, decimal quantity, decimal? unitPrice = null, string? invoiceNo = null) =>
        data.Purchasing.PostWithKeyAsync("/api/supplier-invoices", new
        {
            orderId = receipt.OrderId,
            invoiceNo = invoiceNo ?? NewNo("INV"),
            issuedOn = Today,
            lines = new[] { new { receiptLineId = receipt.Lines[0].ReceiptLineId, quantity, unitPrice } },
        });

    private async Task<InvoiceDetails> RecordedAsync(ReceiptDetails receipt, decimal quantity, decimal? unitPrice = null) =>
        await (await RecordAsync(receipt, quantity, unitPrice)).ReadAsync<InvoiceDetails>();

    private Task<HttpResponseMessage> ActAsync(InvoiceDetails invoice, string action) =>
        data.Purchasing.PostWithKeyAsync($"/api/supplier-invoices/{invoice.InvoiceId}/{action}", new { });

    private async Task<CreditNoteDetails> CreditAsync(InvoiceDetails invoice, decimal net, params int[] returnIds) =>
        await (await data.Purchasing.PostWithKeyAsync($"/api/supplier-invoices/{invoice.InvoiceId}/credit-notes", new
        {
            creditNoteNo = NewNo("CN"),
            issuedOn = Today,
            reason = "Correction",
            subtotalAmount = net,
            taxAmount = decimal.Round(net * 0.2m, 2),
            returnIds,
        })).ReadAsync<CreditNoteDetails>();

    private async Task<int> ReturnAsync(ReceiptDetails receipt, decimal quantity) =>
        (await (await data.Purchasing.PostWithKeyAsync($"/api/goods-receipts/{receipt.ReceiptId}/lines/{receipt.Lines[0].ReceiptLineId}/returns",
            new { quantity, reason = "Damaged", replacementExpected = false })).ReadAsync<ReturnDetails>()).ReturnId;

    private async Task<ThreeWayMatch> MatchAsync(InvoiceDetails invoice) =>
        await (await data.Purchasing.GetAsync($"/api/supplier-invoices/{invoice.InvoiceId}/three-way-match", Cancel)).ReadAsync<ThreeWayMatch>();

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task A_credit_note_for_a_price_that_was_too_high_lets_the_invoice_be_approved_and_paid()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 10);
        var invoice = await RecordedAsync(receipt, 10, TooHigh); // 1,000 too much

        await CreditAsync(invoice, 998.99m); // 1.01 short: outside the tolerance of 1.00
        var uncovered = await MatchAsync(invoice);
        var tooEarly = await ActAsync(invoice, "approve");
        await CreditAsync(invoice, 0.01m);
        var covered = await MatchAsync(invoice);
        var approved = await (await ActAsync(invoice, "approve")).ReadAsync<InvoiceDetails>();
        var paid = await data.PayAsync(invoice.InvoiceId, approved.BalanceDue);

        Assert.Equal((false, false, 998.99m), (uncovered.Matched, uncovered.Lines[0].PriceMatched, uncovered.PriceCreditedAmount));
        var refused = await tooEarly.AssertProblemAsync(HttpStatusCode.Conflict, "three_way_match_failed");
        Assert.Contains("price 1300.00 vs order 1200.00 with 998.99 plus 199.80 VAT credited", refused.GetProperty("title").GetString());
        Assert.Equal((true, true, 999.00m, 100m), (covered.Matched, covered.Lines[0].PriceMatched, covered.PriceCreditedAmount, covered.Lines[0].PriceVariance));
        Assert.Equal(("APPROVED", 14401.20m), (approved.Status, approved.BalanceDue)); // 15,600 less 1,198.80
        Assert.Equal(HttpStatusCode.Created, paid.StatusCode);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task Reversing_the_note_that_corrected_a_price_holds_the_payment_until_another_one_does()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 2);
        var invoice = await RecordedAsync(receipt, 2, TooHigh);
        var note = await CreditAsync(invoice, 200);
        await (await ActAsync(invoice, "approve")).ReadAsync<InvoiceDetails>();
        await (await data.Purchasing.PostWithKeyAsync($"/api/supplier-invoices/{invoice.InvoiceId}/credit-notes/{note.CreditNoteId}/reverse", new { }))
            .ReadAsync<CreditNoteDetails>();

        var held = await data.PayAsync(invoice.InvoiceId, 100);
        await CreditAsync(invoice, 200);
        var paid = await data.PayAsync(invoice.InvoiceId, 2880);

        await held.AssertProblemAsync(HttpStatusCode.Conflict, "three_way_match_failed");
        Assert.Equal(HttpStatusCode.Created, paid.StatusCode);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task A_credit_for_returned_goods_never_passes_for_a_price_correction()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 10);
        var invoice = await RecordedAsync(receipt, 10, TooHigh);
        var returned = await ReturnAsync(receipt, 2);

        await CreditAsync(invoice, 2 * TooHigh, returned); // what the two were billed for, 2,600
        var afterReturn = await MatchAsync(invoice);
        await CreditAsync(invoice, 800); // the 8 that stayed, 100 too much each
        var afterCorrection = await MatchAsync(invoice);
        var approved = await (await ActAsync(invoice, "approve")).ReadAsync<InvoiceDetails>();

        Assert.Equal((false, 0m), (afterReturn.Matched, afterReturn.PriceCreditedAmount));
        Assert.Equal((true, 800m), (afterCorrection.Matched, afterCorrection.PriceCreditedAmount));
        Assert.Equal(8 * BoardPrice * 1.2m, approved.BalanceDue);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    [Trait("Rule", "PUR-19")]
    public async Task Goods_returned_after_a_price_was_corrected_are_credited_at_the_corrected_price()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 10);
        var invoice = await RecordedAsync(receipt, 10, TooHigh);
        await CreditAsync(invoice, 1000);
        await (await ActAsync(invoice, "approve")).ReadAsync<InvoiceDetails>();
        var returned = await ReturnAsync(receipt, 2);
        Task<HttpResponseMessage> SettleAsync(decimal net) => data.Purchasing.PostWithKeyAsync($"/api/supplier-invoices/{invoice.InvoiceId}/credit-notes", new
        {
            creditNoteNo = NewNo("CN"),
            issuedOn = Today,
            reason = "Returned goods",
            subtotalAmount = net,
            taxAmount = decimal.Round(net * 0.2m, 2),
            returnIds = new[] { returned },
        });

        var tooLittle = await SettleAsync((2 * BoardPrice) - 0.05m);
        var settled = await SettleAsync(2 * BoardPrice);
        var match = await MatchAsync(invoice);
        var paid = await data.PayAsync(invoice.InvoiceId, 8 * BoardPrice * 1.2m); // all that's due for the 8 that stayed

        await tooLittle.AssertProblemAsync(HttpStatusCode.Conflict, "credit_note_below_returns");
        Assert.Equal(HttpStatusCode.Created, settled.StatusCode);
        Assert.Equal((true, 800m), (match.Matched, match.PriceCreditedAmount));
        Assert.Equal(HttpStatusCode.Created, paid.StatusCode);
        await api.AssertConsistentAsync();
    }

    private Task<HttpResponseMessage> NoteAsync(InvoiceDetails invoice, decimal net, decimal tax, params int[] returnIds) =>
        data.Purchasing.PostWithKeyAsync($"/api/supplier-invoices/{invoice.InvoiceId}/credit-notes", new
        {
            creditNoteNo = NewNo("CN"),
            issuedOn = Today,
            reason = "Correction",
            subtotalAmount = net,
            taxAmount = tax,
            returnIds,
        });

    [Fact]
    [Trait("Rule", "PUR-12")]
    [Trait("Rule", "PUR-19")]
    public async Task Once_everything_a_corrected_invoice_billed_went_back_nothing_is_left_to_pay()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 10);
        var invoice = await RecordedAsync(receipt, 10, TooHigh);
        await CreditAsync(invoice, 999); // within the tolerance of the 1,000 too much
        await (await ActAsync(invoice, "approve")).ReadAsync<InvoiceDetails>();
        await CreditAsync(invoice, 8 * BoardPrice, await ReturnAsync(receipt, 8));
        var last = await ReturnAsync(receipt, 2);

        var short1 = await NoteAsync(invoice, 2 * BoardPrice, 480, last); // leaves the tolerated 1.00 and its VAT
        var short2 = await NoteAsync(invoice, (2 * BoardPrice) + 1, 480, last);
        var settled = await NoteAsync(invoice, (2 * BoardPrice) + 1, 480.20m, last);
        var paid = await data.PayAsync(invoice.InvoiceId, 0.01m);

        await short1.AssertProblemAsync(HttpStatusCode.Conflict, "credit_note_below_returns");
        await short2.AssertProblemAsync(HttpStatusCode.Conflict, "credit_note_below_returns");
        Assert.Equal(HttpStatusCode.Created, settled.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, paid.StatusCode);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task A_price_is_only_corrected_once_its_VAT_is_credited_too()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 10);
        var invoice = await RecordedAsync(receipt, 10, TooHigh);

        await (await NoteAsync(invoice, 1000, 0)).ReadAsync<CreditNoteDetails>();
        var tooEarly = await ActAsync(invoice, "approve");
        await (await NoteAsync(invoice, 0, 200)).ReadAsync<CreditNoteDetails>();
        var approved = await (await ActAsync(invoice, "approve")).ReadAsync<InvoiceDetails>();

        await tooEarly.AssertProblemAsync(HttpStatusCode.Conflict, "three_way_match_failed");
        Assert.Equal(10 * BoardPrice * 1.2m, approved.BalanceDue);
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task Reversing_a_price_correction_holds_the_payment_also_when_the_goods_went_back_at_the_corrected_price()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 10);
        var invoice = await RecordedAsync(receipt, 10, TooHigh);
        var correction = await CreditAsync(invoice, 1000);
        await (await ActAsync(invoice, "approve")).ReadAsync<InvoiceDetails>();
        await CreditAsync(invoice, 10 * BoardPrice, await ReturnAsync(receipt, 10));
        await (await data.Purchasing.PostWithKeyAsync($"/api/supplier-invoices/{invoice.InvoiceId}/credit-notes/{correction.CreditNoteId}/reverse", new { }))
            .ReadAsync<CreditNoteDetails>();

        var held = await data.PayAsync(invoice.InvoiceId, 1200); // nothing was kept

        await held.AssertProblemAsync(HttpStatusCode.Conflict, "three_way_match_failed");
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task One_note_can_settle_a_return_and_correct_the_price_of_what_stayed()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 10);
        var invoice = await RecordedAsync(receipt, 10, TooHigh);
        var returned = await ReturnAsync(receipt, 2);

        await CreditAsync(invoice, (2 * TooHigh) + 800, returned);

        var match = await MatchAsync(invoice);
        Assert.Equal((true, 800m), (match.Matched, match.PriceCreditedAmount));
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task Returned_goods_another_invoice_billed_count_at_the_highest_price_they_were_billed_at()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 4);
        var invoice = await RecordedAsync(receipt, 2, TooHigh);
        await RecordedAsync(receipt, 2, BoardPrice + 500);
        await CreditAsync(invoice, 200); // corrects this invoice's price
        var before = await MatchAsync(invoice);

        // Goes back: this invoice's 2 at 1,300, and 1 the other invoice billed at 1,700, credited on this one as far as it goes.
        var returned = await ReturnAsync(receipt, 3);
        var tooMuch = await data.Purchasing.PostWithKeyAsync($"/api/supplier-invoices/{invoice.InvoiceId}/credit-notes", new
        {
            creditNoteNo = NewNo("CN"),
            issuedOn = Today,
            reason = "Returned goods",
            subtotalAmount = (2 * TooHigh) + BoardPrice + 500,
            taxAmount = ((2 * TooHigh) + BoardPrice + 500) * 0.2m,
            returnIds = new[] { returned },
        });

        Assert.Equal(200m, before.PriceCreditedAmount);
        await tooMuch.AssertProblemAsync(HttpStatusCode.Conflict, "credit_note_exceeds_total"); // so a price is never hidden in it
    }

    [Fact]
    [Trait("Rule", "PUR-9")]
    public async Task A_cancelled_invoices_number_is_free_for_recording_it_again()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 10);
        var no = NewNo("FAT");
        var mistyped = await (await RecordAsync(receipt, 9, invoiceNo: no)).ReadAsync<InvoiceDetails>();

        var twice = await RecordAsync(receipt, 1, invoiceNo: no);
        await (await ActAsync(mistyped, "cancel")).ReadAsync<InvoiceDetails>();
        var both = await Task.WhenAll(RecordAsync(receipt, 10, invoiceNo: no), RecordAsync(receipt, 10, invoiceNo: no));

        await twice.AssertProblemAsync(HttpStatusCode.Conflict, "supplier_invoice_number_taken");
        var again = await both.Single(response => response.StatusCode == HttpStatusCode.Created).ReadAsync<InvoiceDetails>();
        Assert.Equal((no, 12000m), (again.InvoiceNo, again.SubtotalAmount));
        await both.Single(response => response.StatusCode != HttpStatusCode.Created).AssertProblemAsync(HttpStatusCode.Conflict, "supplier_invoice_number_taken");
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task A_return_credited_on_an_unapproved_invoice_never_covers_for_another_invoices_goods()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 10);
        var approved = await RecordedAsync(receipt, 5);
        await (await ActAsync(approved, "approve")).ReadAsync<InvoiceDetails>();
        var waiting = await RecordedAsync(receipt, 5);
        await CreditAsync(waiting, 5 * BoardPrice, await ReturnAsync(receipt, 5));

        var whileFiveStayed = await data.PayAsync(approved.InvoiceId, 100);
        var second = await ReturnAsync(receipt, 5); // now all ten went back, and these five aren't credited
        var held = await data.PayAsync(approved.InvoiceId, 100);
        await CreditAsync(approved, 5 * BoardPrice, second);
        var match = await MatchAsync(approved);

        Assert.Equal(HttpStatusCode.Created, whileFiveStayed.StatusCode);
        await held.AssertProblemAsync(HttpStatusCode.Conflict, "invoice_order_line_overbilled");
        Assert.True(match.Matched);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-10")]
    public async Task A_price_or_vat_rate_finer_than_two_decimals_is_refused_instead_of_rounded()
    {
        var fineOrder = await data.CreateOrderAsync(BoardSupplier, Board, 10_000, 0.125m);
        var draft = await (await data.CreateOrderAsync(BoardSupplier, Board, 1, 0.13m)).ReadAsync<OrderDetails>();
        var fineChange = await data.Purchasing.PutAsJsonAsync(
            $"/api/purchase-orders/{draft.OrderId}/lines/{draft.Lines[0].OrderLineId}", new { quantity = 1, unitPrice = 0.125m }, Cancel);
        var fineEstimate = await data.Purchasing.PostAsJsonAsync("/api/purchase-requisitions", new
        {
            departmentId = 3,
            requiredBy = Today.AddDays(10),
            lines = new[] { new { itemId = Board, quantity = 1m, estimatedUnitCost = 0.125m } },
        }, Cancel);
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 1);
        var finePrice = await RecordAsync(receipt, 1, BoardPrice + 0.125m);
        var fineRate = await data.RecordInvoiceAsync(receipt.OrderId, [new { receiptLineId = receipt.Lines[0].ReceiptLineId, quantity = 1m, taxRate = 18.005m }]);

        foreach (var refused in new[] { fineOrder, fineChange, fineEstimate, finePrice, fineRate })
        {
            await refused.AssertProblemAsync(HttpStatusCode.BadRequest, "purchasing_amount_too_precise");
        }
        Assert.Equal(0m, await api.QueryAsync<decimal>("SELECT billed_quantity FROM purchasing.goods_receipt_line WHERE receipt_line_id = $1", receipt.Lines[0].ReceiptLineId));
    }

    [Fact]
    [Trait("Rule", "CORE-7")]
    public async Task An_invoice_dated_in_a_closed_period_no_longer_changes_but_an_empty_one_can_be_cancelled()
    {
        var day = Today.AddDays(-3);
        var order = await (await data.Purchasing.PostAsJsonAsync("/api/purchase-orders",
            new { supplierId = BoardSupplier, orderedOn = day, expectedOn = Today, lines = new[] { new { itemId = Board, quantity = 10m } } }, Cancel)).ReadAsync<OrderDetails>();
        await (await data.Purchasing.PostWithKeyAsync($"/api/purchase-orders/{order.OrderId}/approve", new { })).ReadAsync<OrderDetails>();
        var receipt = await (await data.ReceiveAsync(order.OrderId, await data.NewLocationAsync(), order.Lines[0].OrderLineId, 10, receivedOn: day)).ReadAsync<ReceiptDetails>();
        object[] four = [new { receiptLineId = receipt.Lines[0].ReceiptLineId, quantity = 4m }];
        var billed = await (await data.RecordInvoiceAsync(order.OrderId, four, day)).ReadAsync<InvoiceDetails>();
        var empty = await (await data.RecordInvoiceAsync(order.OrderId, null, day)).ReadAsync<InvoiceDetails>();
        await api.ExecuteAsync("INSERT INTO core.closed_period (closed_through, closed_by) VALUES ($1, 1)", Today.AddDays(-1));
        try
        {
            var moreLines = await data.Purchasing.PostWithKeyAsync($"/api/supplier-invoices/{billed.InvoiceId}/lines", new { lines = four });
            var cancelBilled = await ActAsync(billed, "cancel");
            var cancelEmpty = await ActAsync(empty, "cancel");
            var corrected = await CreditAsync(billed, 100); // dated today, so it's the way to correct it

            await moreLines.AssertProblemAsync(HttpStatusCode.Conflict, "posting_period_closed");
            await cancelBilled.AssertProblemAsync(HttpStatusCode.Conflict, "posting_period_closed");
            Assert.Equal("CANCELLED", (await cancelEmpty.ReadAsync<InvoiceDetails>()).Status);
            Assert.Equal(120m, corrected.TotalAmount);
            Assert.Equal(4m, await api.QueryAsync<decimal>("SELECT billed_quantity FROM purchasing.goods_receipt_line WHERE receipt_line_id = $1", receipt.Lines[0].ReceiptLineId));
            await api.AssertConsistentAsync();
        }
        finally
        {
            await api.ExecuteAsync("DELETE FROM core.closed_period");
        }
    }
}
