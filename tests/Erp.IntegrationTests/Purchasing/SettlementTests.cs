using System.Net;
using System.Net.Http.Json;
using Erp.IntegrationTests.Infrastructure;
using Erp.Purchasing.Features.Invoices;
using Erp.Purchasing.Features.Orders;
using Erp.Purchasing.Features.Payments;
using Erp.Purchasing.Features.Receipts;
using Erp.Purchasing.Features.Returns;
using static Erp.IntegrationTests.Purchasing.PurchasingData;

namespace Erp.IntegrationTests.Purchasing;

/// <summary>Supplier invoices, the three-way match, payments, credit notes and returns.</summary>
public sealed class SettlementTests(ErpApi api) : IClassFixture<ErpApi>
{
    private readonly PurchasingData data = new(api);

    private static object Bill(ReceiptLineDetails line, decimal quantity, decimal? unitPrice = null) =>
        new { receiptLineId = line.ReceiptLineId, quantity, unitPrice, taxRate = 20 };

    private Task<HttpResponseMessage> PostAsync(string url) => data.Purchasing.PostWithKeyAsync(url, new { });

    /// <summary>
    /// A credit note number no other test uses. Numbers are unique per supplier (PUR-9), and the tests in this class
    /// share their database and supplier, so a fixed number would clash with the next test that uses it.
    /// </summary>
    private static string NoteNo(string name) => $"{name}-{Interlocked.Increment(ref notes):D4}";

    private static int notes;

    [Fact]
    [Trait("Rule", "PUR-10")]
    public async Task Invoice_totals_are_the_lines_plus_tax()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 3, unitPrice: 333.33m);

        var invoice = await (await data.RecordInvoiceAsync(receipt.OrderId, [Bill(receipt.Lines[0], 3)])).ReadAsync<InvoiceDetails>();

        Assert.Equal((999.99m, 200.00m, 1199.99m, 1199.99m), (invoice.SubtotalAmount, invoice.TaxAmount, invoice.TotalAmount, invoice.BalanceDue));
        Assert.Equal(invoice.SubtotalAmount, invoice.Lines.Sum(l => l.NetAmount));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-11")]
    public async Task An_invoice_bills_no_more_than_was_accepted_and_lines_can_come_later()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 5);
        var (_, other, _) = await data.ReceivedOrderAsync(quantity: 1);

        var invoice = await (await data.RecordInvoiceAsync(receipt.OrderId)).ReadAsync<InvoiceDetails>(); // before the goods: no lines
        var withLines = await (await data.Purchasing.PostWithKeyAsync($"/api/supplier-invoices/{invoice.InvoiceId}/lines",
            new { lines = new[] { Bill(receipt.Lines[0], 4) } })).ReadAsync<InvoiceDetails>();
        var tooMuch = await data.RecordInvoiceAsync(receipt.OrderId, [Bill(receipt.Lines[0], 2)]);
        var otherOrder = await data.RecordInvoiceAsync(receipt.OrderId, [Bill(other.Lines[0], 1)]);

        Assert.Equal((0m, "RECEIVED"), (invoice.TotalAmount, invoice.Status));
        Assert.Equal(5760m, withLines.TotalAmount);
        await tooMuch.AssertProblemAsync(HttpStatusCode.Conflict, "invoice_exceeds_accepted");
        await otherOrder.AssertProblemAsync(HttpStatusCode.BadRequest, "invoice_line_not_on_order");
        Assert.Equal(4m, await api.QueryAsync<decimal>("SELECT billed_quantity FROM purchasing.goods_receipt_line WHERE receipt_line_id = $1", receipt.Lines[0].ReceiptLineId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-9")]
    public async Task An_invoice_takes_the_orders_supplier_and_each_number_is_used_once()
    {
        var (order, receipt, _) = await data.ReceivedOrderAsync(quantity: 2);
        var body = new { orderId = order.OrderId, invoiceNo = $"DUP-{Guid.NewGuid():N}"[..16], issuedOn = Today };

        var first = await (await data.Purchasing.PostWithKeyAsync("/api/supplier-invoices", body)).ReadAsync<InvoiceDetails>();
        var again = await data.Purchasing.PostWithKeyAsync("/api/supplier-invoices", body);

        Assert.Equal((order.SupplierId, order.CurrencyCode), (first.SupplierId, first.CurrencyCode));
        await again.AssertProblemAsync(HttpStatusCode.Conflict, "supplier_invoice_number_taken");
        _ = receipt;
    }

    [Fact]
    [Trait("Rule", "PUR-9")]
    public async Task An_invoice_dated_before_its_order_is_refused()
    {
        var order = await PastOrderAsync(orderedOn: Today.AddDays(-5));
        var invoices = await api.QueryAsync<long>("SELECT count(*) FROM purchasing.supplier_invoice WHERE order_id = $1", order.OrderId);

        var early = await data.RecordInvoiceAsync(order.OrderId, issuedOn: Today.AddDays(-6));
        var afterEarly = await api.QueryAsync<long>("SELECT count(*) FROM purchasing.supplier_invoice WHERE order_id = $1", order.OrderId);
        var sameDay = await (await data.RecordInvoiceAsync(order.OrderId, issuedOn: Today.AddDays(-5))).ReadAsync<InvoiceDetails>();

        await early.AssertProblemAsync(HttpStatusCode.Conflict, "supplier_invoice_before_order");
        Assert.Equal(invoices, afterEarly);
        Assert.Equal(Today.AddDays(-5), sameDay.IssuedOn);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-19")]
    public async Task A_credit_note_without_its_tax_or_net_is_refused()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 1);
        var invoice = await data.ApprovedInvoiceAsync(receipt);
        var url = $"/api/supplier-invoices/{invoice.InvoiceId}/credit-notes";

        var noTax = await data.Purchasing.PostWithKeyAsync(url, new { creditNoteNo = NoteNo("CN-NOTAX"), issuedOn = Today, reason = "Price", subtotalAmount = 10 });
        var noNet = await data.Purchasing.PostWithKeyAsync(url, new { creditNoteNo = NoteNo("CN-NONET"), issuedOn = Today, reason = "Price", taxAmount = 2 });
        var untaxed = await data.Purchasing.PostWithKeyAsync(url,
            new { creditNoteNo = NoteNo("CN-ZERO"), issuedOn = Today, reason = "Price", subtotalAmount = 10, taxAmount = 0 });

        Assert.Equal(HttpStatusCode.BadRequest, noTax.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noNet.StatusCode);
        Assert.Equal(10m, (await untaxed.ReadAsync<CreditNoteDetails>()).TotalAmount);
        Assert.Equal(10m, await api.QueryAsync<decimal>("SELECT credited_amount FROM purchasing.supplier_invoice WHERE invoice_id = $1", invoice.InvoiceId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-19")]
    public async Task A_credit_note_dated_before_its_invoice_is_refused()
    {
        var order = await PastOrderAsync(orderedOn: Today.AddDays(-5));
        var location = await data.NewLocationAsync();
        var receipt = await (await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 1, receivedOn: Today.AddDays(-4)))
            .ReadAsync<ReceiptDetails>();
        var invoice = await (await data.RecordInvoiceAsync(order.OrderId, [Bill(receipt.Lines[0], 1)], issuedOn: Today.AddDays(-3)))
            .ReadAsync<InvoiceDetails>();
        var url = $"/api/supplier-invoices/{invoice.InvoiceId}/credit-notes";
        object Note(DateOnly issuedOn) => new { creditNoteNo = NoteNo("CN-DATE"), issuedOn, reason = "Price", subtotalAmount = 10, taxAmount = 2 };

        var early = await data.Purchasing.PostWithKeyAsync(url, Note(Today.AddDays(-4)));
        var creditedAfterEarly = await api.QueryAsync<decimal>("SELECT credited_amount FROM purchasing.supplier_invoice WHERE invoice_id = $1", invoice.InvoiceId);
        var sameDay = await (await data.Purchasing.PostWithKeyAsync(url, Note(Today.AddDays(-3)))).ReadAsync<CreditNoteDetails>();

        await early.AssertProblemAsync(HttpStatusCode.Conflict, "credit_note_before_invoice");
        Assert.Equal(0m, creditedAfterEarly);
        Assert.Equal(Today.AddDays(-3), sameDay.IssuedOn);
        Assert.Equal(12m, await api.QueryAsync<decimal>("SELECT credited_amount FROM purchasing.supplier_invoice WHERE invoice_id = $1", invoice.InvoiceId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-9")]
    public async Task Each_suppliers_credit_note_numbers_are_used_once_across_its_invoices()
    {
        var (_, firstReceipt, _) = await data.ReceivedOrderAsync(quantity: 1);
        var (_, secondReceipt, _) = await data.ReceivedOrderAsync(quantity: 1);
        var first = await data.ApprovedInvoiceAsync(firstReceipt);
        var second = await data.ApprovedInvoiceAsync(secondReceipt);
        var otherOrder = await data.ApprovedOrderAsync(supplierId: 3, quantity: 1, unitPrice: 100);
        var otherReceipt = await (await data.ReceiveAsync(otherOrder.OrderId, await data.NewLocationAsync(), otherOrder.Lines[0].OrderLineId, 1))
            .ReadAsync<ReceiptDetails>();
        var otherSupplier = await data.ApprovedInvoiceAsync(otherReceipt);
        var number = NoteNo("CN-SUP");

        var note = await (await CreditAsync(first.InvoiceId, number, 10, 2)).ReadAsync<CreditNoteDetails>();
        var sameSupplier = await CreditAsync(second.InvoiceId, number, 10, 2);
        var otherSupplierNote = await CreditAsync(otherSupplier.InvoiceId, number, 10, 2);
        // The supplier's -R note on its other invoice: the reversal can't take that number either.
        var taken = await (await CreditAsync(second.InvoiceId, number + "-R", 1, 0)).ReadAsync<CreditNoteDetails>();
        var reversal = await (await PostAsync($"/api/supplier-invoices/{first.InvoiceId}/credit-notes/{note.CreditNoteId}/reverse")).ReadAsync<CreditNoteDetails>();
        // A note written straight to the table, as a race past the check would be, is refused by the unique key.
        var keyRefuses = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => api.ExecuteAsync(
            """
            INSERT INTO purchasing.supplier_credit_note (credit_note_no, invoice_id, order_id, issued_on, reason, subtotal_amount, tax_amount, recorded_by)
            SELECT $1, invoice_id, order_id, issued_on, 'Race', 0, 0, recorded_by FROM purchasing.supplier_invoice WHERE invoice_id = $2
            """, number, second.InvoiceId));

        await sameSupplier.AssertProblemAsync(HttpStatusCode.Conflict, "credit_note_number_taken");
        Assert.Equal(HttpStatusCode.Created, otherSupplierNote.StatusCode);
        Assert.Equal(number + "-R2", reversal.CreditNoteNo);
        Assert.Equal(number + "-R", taken.CreditNoteNo);
        Assert.Equal("supplier_credit_note_supplier_id_credit_note_no_key", keyRefuses.ConstraintName);
        Assert.Equal(1L, await api.QueryAsync<long>(
            "SELECT count(*) FROM purchasing.supplier_credit_note WHERE invoice_id = $1", second.InvoiceId)); // only the -R note
        await api.AssertConsistentAsync();
    }

    /// <summary>An approved order for 1 board, dated <paramref name="orderedOn"/>.</summary>
    private async Task<OrderDetails> PastOrderAsync(DateOnly orderedOn)
    {
        var order = await (await data.Purchasing.PostAsJsonAsync("/api/purchase-orders", new
        {
            supplierId = BoardSupplier,
            orderedOn,
            expectedOn = Today,
            lines = new[] { new { itemId = Board, quantity = 1m } },
        }, Cancel)).ReadAsync<OrderDetails>();
        return await (await data.Purchasing.PostWithKeyAsync($"/api/purchase-orders/{order.OrderId}/approve", new { })).ReadAsync<OrderDetails>();
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task An_invoice_at_another_price_fails_the_three_way_match()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 2);
        var invoice = await (await data.RecordInvoiceAsync(receipt.OrderId, [Bill(receipt.Lines[0], 2, BoardPrice + 50)])).ReadAsync<InvoiceDetails>();

        var match = await (await data.Purchasing.GetAsync($"/api/supplier-invoices/{invoice.InvoiceId}/three-way-match", Cancel)).ReadAsync<ThreeWayMatch>();
        var approve = await PostAsync($"/api/supplier-invoices/{invoice.InvoiceId}/approve");

        Assert.False(match.Matched);
        var line = Assert.Single(match.Lines);
        Assert.Equal((2m, BoardPrice, 2m, 2m, 50m, 100m, 0m), (line.OrderedQuantity, line.OrderPrice, line.AcceptedQuantity, line.BilledQuantity,
            line.PriceVariance, line.AmountVariance, line.QuantityVariance));
        await approve.AssertProblemAsync(HttpStatusCode.Conflict, "three_way_match_failed");
    }

    [Theory]
    [Trait("Rule", "PUR-12")]
    [InlineData(1, 1200, 1201, true)] // 1.00 apart: the limit in lira, below 0.5% (6.00)
    [InlineData(1, 1200, 1199, true)] // the same below the order price
    [InlineData(1, 1200, 1201.01, false)]
    [InlineData(1, 1200, 1198.99, false)]
    [InlineData(4, 1200, 1200.25, true)] // per line, not per piece: 4 x 0.25 = 1.00
    [InlineData(4, 1200, 1200.26, false)]
    [InlineData(2, 50, 50.25, true)] // 0.50 apart: 0.5% of 100.00, below 1.00
    [InlineData(2, 50, 50.26, false)]
    [InlineData(1, 0, 0.01, false)] // nothing is due on a free line
    public async Task An_invoice_passes_the_price_check_within_the_tolerance(decimal quantity, decimal orderPrice, decimal invoicePrice, bool passes)
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity, orderPrice);
        var invoice = await (await data.RecordInvoiceAsync(receipt.OrderId, [Bill(receipt.Lines[0], quantity, invoicePrice)])).ReadAsync<InvoiceDetails>();

        var match = await (await data.Purchasing.GetAsync($"/api/supplier-invoices/{invoice.InvoiceId}/three-way-match", Cancel)).ReadAsync<ThreeWayMatch>();
        var approve = await PostAsync($"/api/supplier-invoices/{invoice.InvoiceId}/approve");

        Assert.Equal((passes, passes), (match.Matched, Assert.Single(match.Lines).PriceMatched));
        if (passes)
        {
            Assert.Equal("APPROVED", (await approve.ReadAsync<InvoiceDetails>()).Status);
        }
        else
        {
            await approve.AssertProblemAsync(HttpStatusCode.Conflict, "three_way_match_failed");
        }
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task An_invoice_above_the_tolerance_stays_unpaid_until_the_supplier_corrects_it()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 1);
        var wrong = await (await data.RecordInvoiceAsync(receipt.OrderId, [Bill(receipt.Lines[0], 1, BoardPrice + 1.01m)])).ReadAsync<InvoiceDetails>();
        await (await PostAsync($"/api/supplier-invoices/{wrong.InvoiceId}/dispute")).ReadAsync<InvoiceDetails>();

        var whileDisputed = await data.PayAsync(wrong.InvoiceId, 100);
        var resolved = await (await PostAsync($"/api/supplier-invoices/{wrong.InvoiceId}/resolve")).ReadAsync<InvoiceDetails>();
        var approvedAnyway = await PostAsync($"/api/supplier-invoices/{wrong.InvoiceId}/approve");
        await (await PostAsync($"/api/supplier-invoices/{wrong.InvoiceId}/cancel")).ReadAsync<InvoiceDetails>();
        var corrected = await (await data.RecordInvoiceAsync(receipt.OrderId, [Bill(receipt.Lines[0], 1, BoardPrice + 1)])).ReadAsync<InvoiceDetails>();
        await (await PostAsync($"/api/supplier-invoices/{corrected.InvoiceId}/approve")).ReadAsync<InvoiceDetails>();
        var paid = await data.PayAsync(corrected.InvoiceId, 100);

        await whileDisputed.AssertProblemAsync(HttpStatusCode.Conflict, "invoice_disputed");
        Assert.Equal("RECEIVED", resolved.Status); // resolving a dispute approves nothing
        await approvedAnyway.AssertProblemAsync(HttpStatusCode.Conflict, "three_way_match_failed");
        Assert.Equal(HttpStatusCode.Created, paid.StatusCode);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task An_order_in_another_currency_has_no_price_tolerance()
    {
        var order = await (await data.Purchasing.PostAsJsonAsync("/api/purchase-orders", new
        {
            supplierId = BoardSupplier,
            expectedOn = Today.AddDays(7),
            currencyCode = "EUR",
            lines = new[] { new { itemId = Board, quantity = 1m, unitPrice = 1200m } },
        }, Cancel)).ReadAsync<OrderDetails>();
        await (await data.Purchasing.PostWithKeyAsync($"/api/purchase-orders/{order.OrderId}/approve", new { })).ReadAsync<OrderDetails>();
        var receipt = await (await data.ReceiveAsync(order.OrderId, await data.NewLocationAsync(), order.Lines[0].OrderLineId, 1)).ReadAsync<ReceiptDetails>();
        var invoice = await (await data.RecordInvoiceAsync(order.OrderId, [Bill(receipt.Lines[0], 1, 1200.01m)])).ReadAsync<InvoiceDetails>();

        await (await PostAsync($"/api/supplier-invoices/{invoice.InvoiceId}/approve")).AssertProblemAsync(HttpStatusCode.Conflict, "three_way_match_failed");
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task Goods_billed_below_the_order_price_can_be_returned_and_credited_in_full()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 1); // ordered at 1200
        var invoice = await (await data.RecordInvoiceAsync(receipt.OrderId, [Bill(receipt.Lines[0], 1, BoardPrice - 1)])).ReadAsync<InvoiceDetails>();
        await (await PostAsync($"/api/supplier-invoices/{invoice.InvoiceId}/approve")).ReadAsync<InvoiceDetails>();
        var returned = await (await ReturnAsync(receipt, 1, replacement: false)).ReadAsync<ReturnDetails>();

        var below = await CreditAsync(invoice.InvoiceId, NoteNo("CN-LOW"), 1198.99m, 239.80m, returned.ReturnId);
        var full = await CreditAsync(invoice.InvoiceId, NoteNo("CN-ALL"), 1199, 239.80m, returned.ReturnId); // all that was billed

        await below.AssertProblemAsync(HttpStatusCode.Conflict, "credit_note_below_returns");
        Assert.Equal([returned.ReturnId], (await full.ReadAsync<CreditNoteDetails>()).ReturnIds);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task Goods_billed_below_the_order_price_can_be_credited_before_the_invoice_is_approved()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 2); // ordered at 1200
        var invoice = await (await data.RecordInvoiceAsync(receipt.OrderId, [Bill(receipt.Lines[0], 2, 1199.50m)])).ReadAsync<InvoiceDetails>();
        var returned = await (await ReturnAsync(receipt, 1, replacement: false)).ReadAsync<ReturnDetails>();

        var approveUncredited = await PostAsync($"/api/supplier-invoices/{invoice.InvoiceId}/approve");
        var tooLow = await CreditAsync(invoice.InvoiceId, NoteNo("CN-EARLY-S"), 1199.49m, 239.90m, returned.ReturnId);
        await (await CreditAsync(invoice.InvoiceId, NoteNo("CN-EARLY-F"), 1199.50m, 239.90m, returned.ReturnId)).ReadAsync<CreditNoteDetails>();
        var approved = await (await PostAsync($"/api/supplier-invoices/{invoice.InvoiceId}/approve")).ReadAsync<InvoiceDetails>();
        var paid = await data.PayAsync(invoice.InvoiceId, 1439.40m);

        await approveUncredited.AssertProblemAsync(HttpStatusCode.Conflict, "three_way_match_failed");
        await tooLow.AssertProblemAsync(HttpStatusCode.Conflict, "credit_note_below_returns");
        Assert.Equal(1439.40m, approved.BalanceDue); // the one kept
        Assert.Equal(HttpStatusCode.Created, paid.StatusCode);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task A_return_billed_at_two_prices_is_settled_only_by_a_credit_for_both()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 10);
        var invoice = await BilledAtTwoPricesAsync(receipt); // 11999.00 + 2399.80
        var returned = await (await ReturnAsync(receipt, 10, replacement: false)).ReadAsync<ReturnDetails>();

        var atTheLowerPrice = await CreditAsync(invoice.InvoiceId, NoteNo("CN-MIN"), 11990, 2398, returned.ReturnId);
        var held = await data.PayAsync(invoice.InvoiceId, 10.80m);
        await (await CreditAsync(invoice.InvoiceId, NoteNo("CN-BOTH"), 11999, 2399.80m, returned.ReturnId)).ReadAsync<CreditNoteDetails>();
        var after = await (await data.Purchasing.GetAsync($"/api/supplier-invoices/{invoice.InvoiceId}", Cancel)).ReadAsync<InvoiceDetails>();

        var problem = await atTheLowerPrice.AssertProblemAsync(HttpStatusCode.Conflict, "credit_note_below_returns");
        Assert.Contains("11999.00", problem.GetProperty("title").GetString());
        await held.AssertProblemAsync(HttpStatusCode.Conflict, "invoice_order_line_overbilled");
        Assert.Equal(0m, after.BalanceDue);
        await api.AssertConsistentAsync();
    }

    [Theory]
    [InlineData(1, 9)]
    [InlineData(9, 1)]
    [Trait("Rule", "PUR-12")]
    public async Task Goods_billed_at_two_prices_and_returned_in_parts_are_credited_for_exactly_what_was_billed(int first, int second)
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 10);
        var invoice = await BilledAtTwoPricesAsync(receipt);
        var one = await (await ReturnAsync(receipt, first, replacement: false)).ReadAsync<ReturnDetails>();
        var two = await (await ReturnAsync(receipt, second, replacement: false)).ReadAsync<ReturnDetails>();
        var firstNet = first * 1200m - 1; // the cheaper unit is taken first, so a part never needs more than was billed for it
        var secondNet = 11999 - firstNet;

        var note = await (await CreditAsync(invoice.InvoiceId, NoteNo("CN-ONE"), firstNet, firstNet * 0.2m, one.ReturnId)).ReadAsync<CreditNoteDetails>();
        var tooLow = await CreditAsync(invoice.InvoiceId, NoteNo("CN-LOW"), secondNet - 1, (secondNet - 1) * 0.2m, two.ReturnId);
        var held = await data.PayAsync(invoice.InvoiceId, 1.20m);
        await (await CreditAsync(invoice.InvoiceId, NoteNo("CN-TWO"), secondNet, secondNet * 0.2m, two.ReturnId)).ReadAsync<CreditNoteDetails>();
        // Reversing the first note leaves exactly its amount to credit again.
        await (await data.Purchasing.PostWithKeyAsync($"/api/supplier-invoices/{invoice.InvoiceId}/credit-notes/{note.CreditNoteId}/reverse", new { })).ReadAsync<CreditNoteDetails>();
        await (await CreditAsync(invoice.InvoiceId, NoteNo("CN-AGAIN"), firstNet, firstNet * 0.2m, one.ReturnId)).ReadAsync<CreditNoteDetails>();
        var after = await (await data.Purchasing.GetAsync($"/api/supplier-invoices/{invoice.InvoiceId}", Cancel)).ReadAsync<InvoiceDetails>();

        await tooLow.AssertProblemAsync(HttpStatusCode.Conflict, "credit_note_below_returns");
        await held.AssertProblemAsync(HttpStatusCode.Conflict, "invoice_order_line_overbilled");
        Assert.Equal(0m, after.BalanceDue);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task Goods_billed_on_two_invoices_are_credited_at_the_price_each_invoice_billed()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 10);
        var line = receipt.Lines[0];
        var lower = await (await data.RecordInvoiceAsync(receipt.OrderId, [Bill(line, 1, 1199)])).ReadAsync<InvoiceDetails>();
        var higher = await (await data.RecordInvoiceAsync(receipt.OrderId, [Bill(line, 9, 1200.10m)])).ReadAsync<InvoiceDetails>();
        await (await PostAsync($"/api/supplier-invoices/{lower.InvoiceId}/approve")).ReadAsync<InvoiceDetails>();
        await (await PostAsync($"/api/supplier-invoices/{higher.InvoiceId}/approve")).ReadAsync<InvoiceDetails>();
        var nine = await (await ReturnAsync(receipt, 9, replacement: false)).ReadAsync<ReturnDetails>();
        var one = await (await ReturnAsync(receipt, 1, replacement: false)).ReadAsync<ReturnDetails>();

        var atOrderPrice = await CreditAsync(higher.InvoiceId, NoteNo("CN-ORDER"), 10800, 2160, nine.ReturnId);
        await (await CreditAsync(higher.InvoiceId, NoteNo("CN-HIGH"), 10800.90m, 2160.18m, nine.ReturnId)).ReadAsync<CreditNoteDetails>();
        await (await CreditAsync(lower.InvoiceId, NoteNo("CN-LOWER"), 1199, 239.80m, one.ReturnId)).ReadAsync<CreditNoteDetails>();

        await atOrderPrice.AssertProblemAsync(HttpStatusCode.Conflict, "credit_note_below_returns");
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task Goods_billed_at_two_prices_and_vat_rates_are_credited_with_the_net_and_vat_of_the_same_units()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 2);
        var line = receipt.Lines[0].ReceiptLineId;
        var invoice = await (await data.RecordInvoiceAsync(receipt.OrderId,
        [
            new { receiptLineId = line, quantity = 1m, unitPrice = 1199m, taxRate = 20m }, // 1199.00 + 239.80
            new { receiptLineId = line, quantity = 1m, unitPrice = 1200m, taxRate = 10m }, // 1200.00 + 120.00, the cheaper one
        ])).ReadAsync<InvoiceDetails>();
        await (await PostAsync($"/api/supplier-invoices/{invoice.InvoiceId}/approve")).ReadAsync<InvoiceDetails>();
        var one = await (await ReturnAsync(receipt, 1, replacement: false)).ReadAsync<ReturnDetails>();

        // The net of one unit with the VAT of the other covers neither.
        var mixed = await CreditAsync(invoice.InvoiceId, NoteNo("CN-MIXED"), 1199, 120, one.ReturnId);
        var heldAfterMixed = await data.PayAsync(invoice.InvoiceId, 100);
        var first = await (await CreditAsync(invoice.InvoiceId, NoteNo("CN-VAT-1"), 1200, 120, one.ReturnId)).ReadAsync<CreditNoteDetails>();
        var paidForTheOneKept = await data.PayAsync(invoice.InvoiceId, 100);
        await (await PostAsync($"/api/supplier-payments/{(await paidForTheOneKept.ReadAsync<PaymentDetails>()).PaymentId}/reverse")).ReadAsync<PaymentDetails>();

        // With the first note in, the other unit is what is left to credit.
        var two = await (await ReturnAsync(receipt, 1, replacement: false)).ReadAsync<ReturnDetails>();
        var sameAgain = await CreditAsync(invoice.InvoiceId, NoteNo("CN-VAT-X"), 1200, 120, two.ReturnId);
        var heldAgain = await data.PayAsync(invoice.InvoiceId, 100);
        await (await CreditAsync(invoice.InvoiceId, NoteNo("CN-VAT-2"), 1199, 239.80m, two.ReturnId)).ReadAsync<CreditNoteDetails>();
        await (await PostAsync($"/api/supplier-invoices/{invoice.InvoiceId}/credit-notes/{first.CreditNoteId}/reverse")).ReadAsync<CreditNoteDetails>();
        await (await CreditAsync(invoice.InvoiceId, NoteNo("CN-VAT-3"), 1200, 120, one.ReturnId)).ReadAsync<CreditNoteDetails>();
        var after = await (await data.Purchasing.GetAsync($"/api/supplier-invoices/{invoice.InvoiceId}", Cancel)).ReadAsync<InvoiceDetails>();

        await mixed.AssertProblemAsync(HttpStatusCode.Conflict, "credit_note_below_returns");
        await heldAfterMixed.AssertProblemAsync(HttpStatusCode.Conflict, "invoice_order_line_overbilled");
        await sameAgain.AssertProblemAsync(HttpStatusCode.Conflict, "credit_note_below_returns");
        await heldAgain.AssertProblemAsync(HttpStatusCode.Conflict, "invoice_order_line_overbilled");
        Assert.Equal(0m, after.BalanceDue);
        await api.AssertConsistentAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Rule", "PUR-12")]
    public async Task Goods_billed_on_two_invoices_are_never_credited_twice_at_the_cheaper_price(bool reverseTheFirstNote)
    {
        var order = await data.ApprovedOrderAsync(quantity: 4);
        var location = await data.NewLocationAsync();
        var receipt = await (await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 3)).ReadAsync<ReceiptDetails>();
        var kept = await (await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 1)).ReadAsync<ReceiptDetails>();
        var x = await (await data.RecordInvoiceAsync(order.OrderId, [Bill(receipt.Lines[0], 1, 1199), Bill(receipt.Lines[0], 1, 1200)])).ReadAsync<InvoiceDetails>();
        var y = await (await data.RecordInvoiceAsync(order.OrderId, [Bill(receipt.Lines[0], 1, 1200), Bill(kept.Lines[0], 1, 1200)])).ReadAsync<InvoiceDetails>();
        await (await PostAsync($"/api/supplier-invoices/{x.InvoiceId}/approve")).ReadAsync<InvoiceDetails>();
        await (await PostAsync($"/api/supplier-invoices/{y.InvoiceId}/approve")).ReadAsync<InvoiceDetails>();
        var two = await (await ReturnAsync(receipt, 2, replacement: false)).ReadAsync<ReturnDetails>();
        var one = await (await ReturnAsync(receipt, 1, replacement: false)).ReadAsync<ReturnDetails>();

        // Y's own unit and the cheaper one of X, so the last unit left is X's at 1200.
        var onY = await (await CreditAsync(y.InvoiceId, NoteNo("CN-Y"), 2399, 479.80m, two.ReturnId)).ReadAsync<CreditNoteDetails>();
        var cheaperAgain = await CreditAsync(x.InvoiceId, NoteNo("CN-X-LOW"), 1199, 239.80m, one.ReturnId);
        var held = await data.PayAsync(x.InvoiceId, 100);
        var onX = await (await CreditAsync(x.InvoiceId, NoteNo("CN-X"), 1200, 240, one.ReturnId)).ReadAsync<CreditNoteDetails>();

        // A reversed note leaves exactly its own amount to credit again, whichever of the two it is.
        var (invoiceId, note, returnId) = reverseTheFirstNote ? (y.InvoiceId, onY, two.ReturnId) : (x.InvoiceId, onX, one.ReturnId);
        await (await PostAsync($"/api/supplier-invoices/{invoiceId}/credit-notes/{note.CreditNoteId}/reverse")).ReadAsync<CreditNoteDetails>();
        var heldAgain = await data.PayAsync(x.InvoiceId, 100);
        var aLiraShort = await CreditAsync(invoiceId, NoteNo("CN-SHORT"), note.SubtotalAmount - 1, note.TaxAmount, returnId);
        await (await CreditAsync(invoiceId, NoteNo("CN-AGAIN"), note.SubtotalAmount, note.TaxAmount, returnId)).ReadAsync<CreditNoteDetails>();
        var xAfter = await (await data.Purchasing.GetAsync($"/api/supplier-invoices/{x.InvoiceId}", Cancel)).ReadAsync<InvoiceDetails>();
        var yAfter = await (await data.Purchasing.GetAsync($"/api/supplier-invoices/{y.InvoiceId}", Cancel)).ReadAsync<InvoiceDetails>();
        var paid = await data.PayAsync(x.InvoiceId, xAfter.BalanceDue);

        await cheaperAgain.AssertProblemAsync(HttpStatusCode.Conflict, "credit_note_below_returns");
        await held.AssertProblemAsync(HttpStatusCode.Conflict, "invoice_order_line_overbilled");
        await heldAgain.AssertProblemAsync(HttpStatusCode.Conflict, "invoice_order_line_overbilled");
        await aLiraShort.AssertProblemAsync(HttpStatusCode.Conflict, "credit_note_below_returns");
        Assert.Equal(1440m, xAfter.BalanceDue + yAfter.BalanceDue); // the one unit kept
        Assert.Equal(HttpStatusCode.Created, paid.StatusCode);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task Simultaneous_credit_notes_on_two_invoices_never_both_take_the_cheaper_price()
    {
        var order = await data.ApprovedOrderAsync(quantity: 4);
        var location = await data.NewLocationAsync();
        var receipt = await (await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 2)).ReadAsync<ReceiptDetails>();
        var kept = await (await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 2)).ReadAsync<ReceiptDetails>();
        var x = await (await data.RecordInvoiceAsync(order.OrderId, [Bill(receipt.Lines[0], 1, 1199), Bill(receipt.Lines[0], 1, 1200)])).ReadAsync<InvoiceDetails>();
        var y = await (await data.RecordInvoiceAsync(order.OrderId, [Bill(kept.Lines[0], 2, 1200)])).ReadAsync<InvoiceDetails>();
        var first = await (await ReturnAsync(receipt, 1, replacement: false)).ReadAsync<ReturnDetails>();
        var second = await (await ReturnAsync(receipt, 1, replacement: false)).ReadAsync<ReturnDetails>();

        var both = await Task.WhenAll(
            CreditAsync(x.InvoiceId, NoteNo("CN-SIM-X"), 1199, 239.80m, first.ReturnId),
            CreditAsync(y.InvoiceId, NoteNo("CN-SIM-Y"), 1199, 239.80m, second.ReturnId));

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], both.Select(r => r.StatusCode).Order());
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task Returned_goods_nobody_billed_need_no_credit_note()
    {
        var (order, receipt, _) = await data.ReceivedOrderAsync(10);
        var invoice = await (await data.RecordInvoiceAsync(order.OrderId, [Bill(receipt.Lines[0], 6, 1200)])).ReadAsync<InvoiceDetails>();
        await (await PostAsync($"/api/supplier-invoices/{invoice.InvoiceId}/approve")).ReadAsync<InvoiceDetails>();

        // The 4 returned were never billed: 6 billed, 6 kept.
        await (await ReturnAsync(receipt, 4, replacement: false)).ReadAsync<ReturnDetails>();
        var paid = await data.PayAsync(invoice.InvoiceId, 1000);

        // One more: 6 billed, 5 kept, so the supplier owes a credit for that one.
        var billedOne = await (await ReturnAsync(receipt, 1, replacement: false)).ReadAsync<ReturnDetails>();
        var held = await data.PayAsync(invoice.InvoiceId, 100);
        await (await CreditAsync(invoice.InvoiceId, NoteNo("CN-ONE"), 1200, 240, billedOne.ReturnId)).ReadAsync<CreditNoteDetails>();
        var rest = await data.PayAsync(invoice.InvoiceId, 6200); // 5 x 1440 - 1000

        Assert.Equal(HttpStatusCode.Created, paid.StatusCode);
        await held.AssertProblemAsync(HttpStatusCode.Conflict, "invoice_order_line_overbilled");
        Assert.Equal(HttpStatusCode.Created, rest.StatusCode);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task Billed_and_unbilled_goods_returned_separately_are_credited_for_the_billed_ones_only()
    {
        var (order, receipt, _) = await data.ReceivedOrderAsync(10);
        var invoice = await (await data.RecordInvoiceAsync(order.OrderId, [Bill(receipt.Lines[0], 6, 1199.90m)])).ReadAsync<InvoiceDetails>();
        await (await PostAsync($"/api/supplier-invoices/{invoice.InvoiceId}/approve")).ReadAsync<InvoiceDetails>();
        var billed = await (await ReturnAsync(receipt, 6, replacement: false)).ReadAsync<ReturnDetails>();
        await (await ReturnAsync(receipt, 2, replacement: false)).ReadAsync<ReturnDetails>();

        // The billed 6 at the billed price, then the 2 kept are billed and paid.
        await (await CreditAsync(invoice.InvoiceId, NoteNo("CN-BILLED"), 7199.40m, 1439.88m, billed.ReturnId)).ReadAsync<CreditNoteDetails>();
        var kept = await (await data.RecordInvoiceAsync(order.OrderId, [Bill(receipt.Lines[0], 2, 1200)])).ReadAsync<InvoiceDetails>();
        await (await PostAsync($"/api/supplier-invoices/{kept.InvoiceId}/approve")).ReadAsync<InvoiceDetails>();
        var paid = await data.PayAsync(kept.InvoiceId, 2880);

        var credited = await (await data.Purchasing.GetAsync($"/api/supplier-invoices/{invoice.InvoiceId}", Cancel)).ReadAsync<InvoiceDetails>();
        Assert.Equal(0m, credited.BalanceDue);
        Assert.Equal(HttpStatusCode.Created, paid.StatusCode);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task A_return_of_more_than_was_billed_is_settled_by_a_new_invoice_for_what_was_kept()
    {
        var (order, receipt, _) = await data.ReceivedOrderAsync(10);
        var invoice = await (await data.RecordInvoiceAsync(order.OrderId, [Bill(receipt.Lines[0], 6, 1200)])).ReadAsync<InvoiceDetails>();
        var returned = await (await ReturnAsync(receipt, 8, replacement: false)).ReadAsync<ReturnDetails>();

        // Naming the return asks for all 8, and the invoice only has 6 to credit.
        var billedOnly = await CreditAsync(invoice.InvoiceId, NoteNo("CN-SIX"), 7200, 1440, returned.ReturnId);
        await (await PostAsync($"/api/supplier-invoices/{invoice.InvoiceId}/cancel")).ReadAsync<InvoiceDetails>();
        var kept = await (await data.RecordInvoiceAsync(order.OrderId, [Bill(receipt.Lines[0], 2, 1200)])).ReadAsync<InvoiceDetails>();
        await (await PostAsync($"/api/supplier-invoices/{kept.InvoiceId}/approve")).ReadAsync<InvoiceDetails>();
        var paid = await data.PayAsync(kept.InvoiceId, 2880);

        await billedOnly.AssertProblemAsync(HttpStatusCode.Conflict, "credit_note_below_returns");
        Assert.Equal(HttpStatusCode.Created, paid.StatusCode);
        await api.AssertConsistentAsync();
    }

    /// <summary>One approved invoice for the 10 received: 1 at 1199 and 9 at 1200.</summary>
    private async Task<InvoiceDetails> BilledAtTwoPricesAsync(ReceiptDetails receipt)
    {
        var line = receipt.Lines[0];
        var invoice = await (await data.RecordInvoiceAsync(receipt.OrderId, [Bill(line, 1, 1199), Bill(line, 9, 1200)])).ReadAsync<InvoiceDetails>();
        return await (await PostAsync($"/api/supplier-invoices/{invoice.InvoiceId}/approve")).ReadAsync<InvoiceDetails>();
    }

    [Fact]
    [Trait("Rule", "PUR-13")]
    public async Task Only_approved_undisputed_invoices_are_paid()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 2);
        var received = await (await data.RecordInvoiceAsync(receipt.OrderId, [Bill(receipt.Lines[0], 1)])).ReadAsync<InvoiceDetails>();
        var unapproved = await data.PayAsync(received.InvoiceId, 100);
        await (await PostAsync($"/api/supplier-invoices/{received.InvoiceId}/approve")).ReadAsync<InvoiceDetails>();
        await (await PostAsync($"/api/supplier-invoices/{received.InvoiceId}/dispute")).ReadAsync<InvoiceDetails>();
        var disputed = await data.PayAsync(received.InvoiceId, 100);
        var resolved = await (await PostAsync($"/api/supplier-invoices/{received.InvoiceId}/resolve")).ReadAsync<InvoiceDetails>();
        var paid = await data.PayAsync(received.InvoiceId, 100);

        await unapproved.AssertProblemAsync(HttpStatusCode.Conflict, "invoice_not_approved");
        await disputed.AssertProblemAsync(HttpStatusCode.Conflict, "invoice_disputed");
        Assert.Equal("APPROVED", resolved.Status);
        Assert.Equal(HttpStatusCode.Created, paid.StatusCode);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-14")]
    public async Task A_payment_fits_the_invoices_supplier_and_date()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 1);
        var invoice = await data.ApprovedInvoiceAsync(receipt);

        var otherSupplier = await data.PayAsync(invoice.InvoiceId, 100, supplierId: 3);
        var early = await data.PayAsync(invoice.InvoiceId, 100, paidOn: invoice.IssuedOn.AddDays(-1));

        await otherSupplier.AssertProblemAsync(HttpStatusCode.Conflict, "payment_supplier_mismatch");
        await early.AssertProblemAsync(HttpStatusCode.Conflict, "payment_before_invoice");
    }

    [Fact]
    [Trait("Rule", "PUR-15")]
    public async Task Payments_never_exceed_the_invoice_or_the_payment()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 1);
        var invoice = await data.ApprovedInvoiceAsync(receipt); // 1440.00

        var over = await data.PayAsync(invoice.InvoiceId, 1440.01m);
        var overAllocated = await data.PayAsync(invoice.InvoiceId, 100, paymentAmount: 50);

        await over.AssertProblemAsync(HttpStatusCode.Conflict, "payment_exceeds_balance");
        await overAllocated.AssertProblemAsync(HttpStatusCode.Conflict, "allocation_exceeds_payment");
    }

    [Fact]
    [Trait("Rule", "PUR-15")]
    public async Task Twenty_simultaneous_payments_pay_the_invoice_once()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 1);
        var invoice = await data.ApprovedInvoiceAsync(receipt); // 1440.00

        var responses = await Http.ParallelAsync(20, _ => data.PayAsync(invoice.InvoiceId, 360));

        Assert.Equal(4, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(1440m, await api.QueryAsync<decimal>("SELECT paid_amount FROM purchasing.supplier_invoice WHERE invoice_id = $1", invoice.InvoiceId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-16")]
    public async Task Reversing_a_payment_lowers_the_paid_amount_once()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 1);
        var invoice = await data.ApprovedInvoiceAsync(receipt);
        var payment = await (await data.PayAsync(invoice.InvoiceId, 1000)).ReadAsync<PaymentDetails>();

        var reversal = await (await PostAsync($"/api/supplier-payments/{payment.PaymentId}/reverse")).ReadAsync<PaymentDetails>();
        var twice = await PostAsync($"/api/supplier-payments/{payment.PaymentId}/reverse");
        var ofReversal = await PostAsync($"/api/supplier-payments/{reversal.PaymentId}/reverse");
        var after = await (await data.Purchasing.GetAsync($"/api/supplier-invoices/{invoice.InvoiceId}", Cancel)).ReadAsync<InvoiceDetails>();

        Assert.Equal((payment.PaymentId, 1000m), (reversal.ReversesPaymentId, reversal.Amount));
        await twice.AssertProblemAsync(HttpStatusCode.Conflict, "supplier_payment_already_reversed");
        await ofReversal.AssertProblemAsync(HttpStatusCode.Conflict, "supplier_payment_reversal_final");
        Assert.Equal((0m, 1440m), (after.PaidAmount, after.BalanceDue));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-17")]
    public async Task Approved_invoices_take_no_new_lines_and_are_cancelled_instead_of_deleted()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 4);
        var invoice = await data.ApprovedInvoiceAsync(receipt with { Lines = [receipt.Lines[0] with { AcceptedQuantity = 2 }] });

        var addLine = await data.Purchasing.PostWithKeyAsync($"/api/supplier-invoices/{invoice.InvoiceId}/lines", new { lines = new[] { Bill(receipt.Lines[0], 1) } });
        var delete = await data.Purchasing.DeleteAsync($"/api/supplier-invoices/{invoice.InvoiceId}", Cancel);
        var cancelled = await (await PostAsync($"/api/supplier-invoices/{invoice.InvoiceId}/cancel")).ReadAsync<InvoiceDetails>();
        var rebilled = await data.RecordInvoiceAsync(receipt.OrderId, [Bill(receipt.Lines[0], 4)]);

        await addLine.AssertProblemAsync(HttpStatusCode.Conflict, "supplier_invoice_not_open");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, delete.StatusCode);
        Assert.Equal("CANCELLED", cancelled.Status);
        Assert.Equal(HttpStatusCode.Created, rebilled.StatusCode); // the cancelled invoice no longer bills the goods
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-18")]
    public async Task Only_accepted_goods_are_returned_and_a_replacement_reopens_the_order()
    {
        var (order, receipt, location) = await data.ReceivedOrderAsync(quantity: 3);
        var line = receipt.Lines[0];
        var url = $"/api/goods-receipts/{receipt.ReceiptId}/lines/{line.ReceiptLineId}/returns";

        var tooMany = await data.Purchasing.PostWithKeyAsync(url, new { quantity = 4, reason = "Scratched" });
        var returned = await (await data.Purchasing.PostWithKeyAsync(url, new { quantity = 2, reason = "Scratched", replacementExpected = true }))
            .ReadAsync<ReturnDetails>();
        var reopened = await (await data.Purchasing.GetAsync($"/api/purchase-orders/{order.OrderId}", Cancel)).ReadAsync<OrderDetails>();
        var replacement = await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 2);

        await tooMany.AssertProblemAsync(HttpStatusCode.Conflict, "return_exceeds_accepted");
        Assert.Equal("PURCHASE_RETURN", await api.QueryAsync<string>("SELECT movement_type FROM inventory.stock_movement WHERE movement_id = $1", returned.MovementId));
        Assert.Equal(("SENT", 1m), (reopened.Status, reopened.Lines[0].ReceivedQuantity));
        Assert.Equal(HttpStatusCode.Created, replacement.StatusCode);
        Assert.Equal(3m, await data.StockAsync(location));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-19")]
    public async Task Credit_notes_lower_the_balance_and_refunds_stay_within_the_overpayment()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 1);
        var invoice = await data.ApprovedInvoiceAsync(receipt); // 1440.00
        await (await data.PayAsync(invoice.InvoiceId, 1440)).ReadAsync<PaymentDetails>();
        var creditUrl = $"/api/supplier-invoices/{invoice.InvoiceId}/credit-notes";

        var tooBig = await data.Purchasing.PostWithKeyAsync(creditUrl, new { creditNoteNo = NoteNo("CN-BIG"), issuedOn = Today, reason = "Price", subtotalAmount = 1200, taxAmount = 241 });
        var note = await (await data.Purchasing.PostWithKeyAsync(creditUrl, new { creditNoteNo = NoteNo("CN-1"), issuedOn = Today, reason = "Price", subtotalAmount = 100, taxAmount = 20 }))
            .ReadAsync<CreditNoteDetails>();
        var overRefund = await data.PayAsync(invoice.InvoiceId, 120.01m, type: "REFUND");
        var refund = await data.PayAsync(invoice.InvoiceId, 120, type: "REFUND");
        var newPayment = await data.PayAsync(invoice.InvoiceId, 0.01m);
        var after = await (await data.Purchasing.GetAsync($"/api/supplier-invoices/{invoice.InvoiceId}", Cancel)).ReadAsync<InvoiceDetails>();

        await tooBig.AssertProblemAsync(HttpStatusCode.Conflict, "credit_note_exceeds_total");
        Assert.Equal(120m, note.TotalAmount);
        await overRefund.AssertProblemAsync(HttpStatusCode.Conflict, "refund_exceeds_overpaid");
        Assert.Equal(HttpStatusCode.Created, refund.StatusCode);
        await newPayment.AssertProblemAsync(HttpStatusCode.Conflict, "payment_exceeds_balance");
        Assert.Equal((1440m, 120m, 120m, 0m), (after.PaidAmount, after.CreditedAmount, after.RefundedAmount, after.BalanceDue));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task Replacement_goods_are_not_billed_again_until_the_return_is_credited()
    {
        var (order, receipt, location) = await data.ReceivedOrderAsync(quantity: 3);
        var first = await data.ApprovedInvoiceAsync(receipt); // bills all 3
        var returned = await (await data.Purchasing.PostWithKeyAsync(
                $"/api/goods-receipts/{receipt.ReceiptId}/lines/{receipt.Lines[0].ReceiptLineId}/returns",
                new { quantity = 2, reason = "Scratched", replacementExpected = true }))
            .ReadAsync<ReturnDetails>();
        var replacement = await (await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 2)).ReadAsync<ReceiptDetails>();
        var second = await (await data.RecordInvoiceAsync(order.OrderId, [Bill(replacement.Lines[0], 2)])).ReadAsync<InvoiceDetails>();

        var billedTwice = await PostAsync($"/api/supplier-invoices/{second.InvoiceId}/approve");
        var match = await (await data.Purchasing.GetAsync($"/api/supplier-invoices/{second.InvoiceId}/three-way-match", Cancel)).ReadAsync<ThreeWayMatch>();
        await (await data.Purchasing.PostWithKeyAsync($"/api/supplier-invoices/{first.InvoiceId}/credit-notes", new
        {
            creditNoteNo = NoteNo("CN-RET"),
            issuedOn = Today,
            reason = "Returned goods",
            subtotalAmount = 2400,
            taxAmount = 480,
            returnIds = new[] { returned.ReturnId },
        })).ReadAsync<CreditNoteDetails>();
        var approved = await PostAsync($"/api/supplier-invoices/{second.InvoiceId}/approve");

        await billedTwice.AssertProblemAsync(HttpStatusCode.Conflict, "three_way_match_failed");
        Assert.Equal((5m, 3m, false), (match.Lines[0].OrderLineBilledQuantity, match.Lines[0].OrderLineKeptQuantity, match.Matched));
        Assert.Equal("APPROVED", (await approved.ReadAsync<InvoiceDetails>()).Status);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-17")]
    public async Task An_order_with_a_live_invoice_is_not_cancelled()
    {
        var order = await data.ApprovedOrderAsync(quantity: 2);
        var invoice = await (await data.RecordInvoiceAsync(order.OrderId)).ReadAsync<InvoiceDetails>(); // before the goods

        var refused = await PostAsync($"/api/purchase-orders/{order.OrderId}/cancel");
        await (await PostAsync($"/api/supplier-invoices/{invoice.InvoiceId}/cancel")).ReadAsync<InvoiceDetails>();
        var cancelled = await PostAsync($"/api/purchase-orders/{order.OrderId}/cancel");

        await refused.AssertProblemAsync(HttpStatusCode.Conflict, "purchase_order_has_invoices");
        Assert.Equal("CANCELLED", (await cancelled.ReadAsync<OrderDetails>()).Status);
    }

    [Fact]
    [Trait("Rule", "PUR-19")]
    public async Task A_refunded_overpayment_is_reversed_before_what_caused_it()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 1);
        var invoice = await data.ApprovedInvoiceAsync(receipt); // 1440.00
        var payment = await (await data.PayAsync(invoice.InvoiceId, 1440)).ReadAsync<PaymentDetails>();
        var note = await (await data.Purchasing.PostWithKeyAsync($"/api/supplier-invoices/{invoice.InvoiceId}/credit-notes",
            new { creditNoteNo = NoteNo("CN-1"), issuedOn = Today, reason = "Price", subtotalAmount = 100, taxAmount = 20 })).ReadAsync<CreditNoteDetails>();
        var refund = await (await data.PayAsync(invoice.InvoiceId, 120, type: "REFUND")).ReadAsync<PaymentDetails>();

        var paymentFirst = await PostAsync($"/api/supplier-payments/{payment.PaymentId}/reverse");
        var noteFirst = await PostAsync($"/api/supplier-invoices/{invoice.InvoiceId}/credit-notes/{note.CreditNoteId}/reverse");
        await (await PostAsync($"/api/supplier-payments/{refund.PaymentId}/reverse")).ReadAsync<PaymentDetails>();
        var noteAfter = await PostAsync($"/api/supplier-invoices/{invoice.InvoiceId}/credit-notes/{note.CreditNoteId}/reverse");

        await paymentFirst.AssertProblemAsync(HttpStatusCode.Conflict, "reversal_leaves_refund");
        await noteFirst.AssertProblemAsync(HttpStatusCode.Conflict, "reversal_leaves_refund");
        Assert.Equal(HttpStatusCode.Created, noteAfter.StatusCode);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task An_invoice_whose_returns_were_credited_before_approval_can_still_be_approved()
    {
        // Received 3, billed 3 and not approved yet; then 2 go back with no replacement and a credit note settles them.
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 3);
        var line = receipt.Lines[0];
        var invoice = await (await data.RecordInvoiceAsync(receipt.OrderId, [new { receiptLineId = line.ReceiptLineId, quantity = 3m }]))
            .ReadAsync<InvoiceDetails>();
        var returned = await (await data.Purchasing.PostWithKeyAsync(
            $"/api/goods-receipts/{receipt.ReceiptId}/lines/{line.ReceiptLineId}/returns", new { quantity = 2, reason = "Scratched" })).ReadAsync<ReturnDetails>();
        await (await data.Purchasing.PostWithKeyAsync($"/api/supplier-invoices/{invoice.InvoiceId}/credit-notes", new
        {
            creditNoteNo = NoteNo("CN-EARLY"),
            issuedOn = Today,
            reason = "Returned",
            subtotalAmount = 2400,
            taxAmount = 480,
            returnIds = new[] { returned.ReturnId },
        })).ReadAsync<CreditNoteDetails>();

        var match = await (await data.Purchasing.GetAsync($"/api/supplier-invoices/{invoice.InvoiceId}/three-way-match", Cancel)).ReadAsync<ThreeWayMatch>();
        var approve = await PostAsync($"/api/supplier-invoices/{invoice.InvoiceId}/approve");
        var approved = await approve.ReadAsync<InvoiceDetails>();
        var paid = await data.PayAsync(invoice.InvoiceId, approved.BalanceDue);

        // Billed 3 less the 2 credited is the 1 kept, so the match passes, the invoice is approved and the rest is paid.
        Assert.True(match.Matched);
        Assert.Equal((1m, 0m), (match.Lines[0].BilledQuantity, match.Lines[0].QuantityVariance));
        Assert.Equal(("APPROVED", 1440m), (approved.Status, approved.BalanceDue));
        Assert.Equal(HttpStatusCode.Created, paid.StatusCode);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-15")]
    public async Task A_payment_must_go_to_invoices_in_full()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 1);
        var invoice = await data.ApprovedInvoiceAsync(receipt); // 1440.00

        var partly = await data.PayAsync(invoice.InvoiceId, 1000, paymentAmount: 1440);
        var after = await (await data.Purchasing.GetAsync($"/api/supplier-invoices/{invoice.InvoiceId}", Cancel)).ReadAsync<InvoiceDetails>();
        var allocations = await api.QueryAsync<long>("SELECT count(*) FROM purchasing.supplier_payment_allocation WHERE invoice_id = $1", invoice.InvoiceId);
        var full = await data.PayAsync(invoice.InvoiceId, 1440);

        var problem = await partly.AssertProblemAsync(HttpStatusCode.Conflict, "payment_not_allocated");
        Assert.Contains("1440", problem.GetProperty("title").GetString(), StringComparison.Ordinal);
        Assert.Equal(0L, allocations);
        Assert.Equal(1440m, after.BalanceDue);
        Assert.Equal(HttpStatusCode.Created, full.StatusCode);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-18")]
    public async Task A_return_can_be_credited_again_after_its_credit_note_is_reversed()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 2);
        var invoice = await data.ApprovedInvoiceAsync(receipt);
        var returned = await (await data.Purchasing.PostWithKeyAsync(
            $"/api/goods-receipts/{receipt.ReceiptId}/lines/{receipt.Lines[0].ReceiptLineId}/returns", new { quantity = 1, reason = "Scratched" })).ReadAsync<ReturnDetails>();
        var url = $"/api/supplier-invoices/{invoice.InvoiceId}/credit-notes";
        var note = await (await data.Purchasing.PostWithKeyAsync(url,
            new { creditNoteNo = NoteNo("CN-A"), issuedOn = Today, reason = "Returned", subtotalAmount = 1200, taxAmount = 240, returnIds = new[] { returned.ReturnId } })).ReadAsync<CreditNoteDetails>();

        await (await PostAsync($"{url}/{note.CreditNoteId}/reverse")).ReadAsync<CreditNoteDetails>();
        var again = await data.Purchasing.PostWithKeyAsync(url,
            new { creditNoteNo = NoteNo("CN-B"), issuedOn = Today, reason = "Returned", subtotalAmount = 1200, taxAmount = 240, returnIds = new[] { returned.ReturnId } });

        Assert.Equal([returned.ReturnId], (await again.ReadAsync<CreditNoteDetails>()).ReturnIds);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task Reversing_the_credit_for_returned_goods_holds_payments_until_they_are_credited_again()
    {
        var (order, receipt, location) = await data.ReceivedOrderAsync(quantity: 3);
        var first = await data.ApprovedInvoiceAsync(receipt); // bills all 3
        var returned = await (await data.Purchasing.PostWithKeyAsync(
                $"/api/goods-receipts/{receipt.ReceiptId}/lines/{receipt.Lines[0].ReceiptLineId}/returns",
                new { quantity = 2, reason = "Scratched", replacementExpected = true }))
            .ReadAsync<ReturnDetails>();
        var creditUrl = $"/api/supplier-invoices/{first.InvoiceId}/credit-notes";
        var credit = new { creditNoteNo = NoteNo("CN-RET"), issuedOn = Today, reason = "Returned goods", subtotalAmount = 2400, taxAmount = 480, returnIds = new[] { returned.ReturnId } };
        var note = await (await data.Purchasing.PostWithKeyAsync(creditUrl, credit)).ReadAsync<CreditNoteDetails>();
        var replacement = await (await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 2)).ReadAsync<ReceiptDetails>();
        var second = await (await data.RecordInvoiceAsync(order.OrderId, [Bill(replacement.Lines[0], 2)])).ReadAsync<InvoiceDetails>();
        await (await PostAsync($"/api/supplier-invoices/{second.InvoiceId}/approve")).ReadAsync<InvoiceDetails>(); // 3 + 2 - 2 = 3

        await (await PostAsync($"{creditUrl}/{note.CreditNoteId}/reverse")).ReadAsync<CreditNoteDetails>(); // billed 5 against 3 again
        var payFirst = await data.PayAsync(first.InvoiceId, 100);
        var paySecond = await data.PayAsync(second.InvoiceId, 100);
        await (await data.Purchasing.PostWithKeyAsync(creditUrl, credit with { creditNoteNo = NoteNo("CN-RET-2") })).ReadAsync<CreditNoteDetails>();
        var paidAfterCredit = await data.PayAsync(second.InvoiceId, 100);

        var problem = await paySecond.AssertProblemAsync(HttpStatusCode.Conflict, "invoice_order_line_overbilled");
        Assert.Contains("billed 5.000 vs kept 3.000", problem.GetProperty("title").GetString());
        await payFirst.AssertProblemAsync(HttpStatusCode.Conflict, "invoice_order_line_overbilled");
        Assert.Equal(HttpStatusCode.Created, paidAfterCredit.StatusCode);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task A_failed_match_names_every_check_that_failed()
    {
        var (order, receipt, location) = await data.ReceivedOrderAsync(quantity: 3);
        await data.ApprovedInvoiceAsync(receipt);
        await (await data.Purchasing.PostWithKeyAsync($"/api/goods-receipts/{receipt.ReceiptId}/lines/{receipt.Lines[0].ReceiptLineId}/returns",
            new { quantity = 2, reason = "Scratched", replacementExpected = true })).ReadAsync<ReturnDetails>();
        var replacement = await (await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 2)).ReadAsync<ReceiptDetails>();
        var second = await (await data.RecordInvoiceAsync(order.OrderId, [Bill(replacement.Lines[0], 2, BoardPrice + 1)])).ReadAsync<InvoiceDetails>();

        var problem = await (await PostAsync($"/api/supplier-invoices/{second.InvoiceId}/approve")).AssertProblemAsync(HttpStatusCode.Conflict, "three_way_match_failed");

        var title = problem.GetProperty("title").GetString();
        Assert.Contains("price 1201.00 vs order 1200.00", title);
        Assert.Contains("order line billed 5.000 vs kept 3.000", title);
    }

    [Fact]
    [Trait("Rule", "PUR-18")]
    public async Task An_order_closed_by_hand_stays_closed_after_a_replacement_return()
    {
        var order = await data.ApprovedOrderAsync(quantity: 4);
        var location = await data.NewLocationAsync();
        var receipt = await (await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 2)).ReadAsync<ReceiptDetails>();
        await (await PostAsync($"/api/purchase-orders/{order.OrderId}/close")).ReadAsync<OrderDetails>();

        await (await data.Purchasing.PostWithKeyAsync($"/api/goods-receipts/{receipt.ReceiptId}/lines/{receipt.Lines[0].ReceiptLineId}/returns",
            new { quantity = 1, reason = "Scratched", replacementExpected = true })).ReadAsync<ReturnDetails>();
        var after = await (await data.Purchasing.GetAsync($"/api/purchase-orders/{order.OrderId}", Cancel)).ReadAsync<OrderDetails>();

        Assert.Equal(("CLOSED", 1m), (after.Status, after.Lines[0].ReceivedQuantity));
        await api.AssertConsistentAsync();
    }

    private Task<HttpResponseMessage> ReturnAsync(ReceiptDetails receipt, decimal quantity, bool replacement) =>
        data.Purchasing.PostWithKeyAsync($"/api/goods-receipts/{receipt.ReceiptId}/lines/{receipt.Lines[0].ReceiptLineId}/returns",
            new { quantity, reason = "Scratched", replacementExpected = replacement });

    private Task<HttpResponseMessage> CreditAsync(int invoiceId, string creditNoteNo, decimal subtotal, decimal tax, params int[] returnIds) =>
        data.Purchasing.PostWithKeyAsync($"/api/supplier-invoices/{invoiceId}/credit-notes",
            new { creditNoteNo, issuedOn = Today, reason = "Returned goods", subtotalAmount = subtotal, taxAmount = tax, returnIds });

    /// <summary>Payments, allocations and the invoices' running totals, to show that a refused request changed none of them.</summary>
    private async Task<string> SettlementStateAsync(params int[] invoiceIds) =>
        string.Join(" | ",
            await api.QueryAsync<long>("SELECT count(*) FROM purchasing.supplier_payment"),
            await api.QueryAsync<long>("SELECT count(*) FROM purchasing.supplier_payment_allocation"),
            await api.QueryAsync<long>("SELECT count(*) FROM purchasing.supplier_credit_note"),
            await api.QueryAsync<string>(
                "SELECT string_agg(concat_ws('/', paid_amount, credited_amount, refunded_amount), ',' ORDER BY invoice_id) FROM purchasing.supplier_invoice WHERE invoice_id = ANY($1)",
                invoiceIds));

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task Replacements_on_a_line_not_fully_delivered_are_billed_only_once()
    {
        var order = await data.ApprovedOrderAsync(quantity: 10);
        var location = await data.NewLocationAsync();
        var receipt = await (await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 3)).ReadAsync<ReceiptDetails>();
        var first = await data.ApprovedInvoiceAsync(receipt); // bills 3 of the 10 ordered, 4320.00
        await (await ReturnAsync(receipt, 2, replacement: true)).ReadAsync<ReturnDetails>();

        var payWhileReturned = await data.PayAsync(first.InvoiceId, 100); // billed 3, kept 1
        var replacement = await (await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 2)).ReadAsync<ReceiptDetails>();
        var second = await (await data.RecordInvoiceAsync(order.OrderId, [Bill(replacement.Lines[0], 2)])).ReadAsync<InvoiceDetails>();
        var billedTwice = await PostAsync($"/api/supplier-invoices/{second.InvoiceId}/approve");
        var payFirst = await data.PayAsync(first.InvoiceId, 4320); // the second invoice isn't approved, so it holds nothing up

        var held = await payWhileReturned.AssertProblemAsync(HttpStatusCode.Conflict, "invoice_order_line_overbilled");
        Assert.Contains("billed 3.000 vs kept 1.000", held.GetProperty("title").GetString());
        var refused = await billedTwice.AssertProblemAsync(HttpStatusCode.Conflict, "three_way_match_failed");
        Assert.Contains("order line billed 5.000 vs kept 3.000", refused.GetProperty("title").GetString());
        Assert.Equal(HttpStatusCode.Created, payFirst.StatusCode);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task A_replacement_after_a_credited_return_is_billed_only_for_what_was_kept()
    {
        var (order, receipt, location) = await data.ReceivedOrderAsync(quantity: 3);
        var invoice = await data.ApprovedInvoiceAsync(receipt); // bills all 3
        var credited = await (await ReturnAsync(receipt, 2, replacement: false)).ReadAsync<ReturnDetails>();
        await (await CreditAsync(invoice.InvoiceId, NoteNo("CN-2"), 2400, 480, credited.ReturnId)).ReadAsync<CreditNoteDetails>();
        await (await ReturnAsync(receipt, 1, replacement: true)).ReadAsync<ReturnDetails>();
        var replacement = await (await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 1)).ReadAsync<ReceiptDetails>();
        var second = await (await data.RecordInvoiceAsync(order.OrderId, [Bill(replacement.Lines[0], 1)])).ReadAsync<InvoiceDetails>();

        var approve = await PostAsync($"/api/supplier-invoices/{second.InvoiceId}/approve");

        var refused = await approve.AssertProblemAsync(HttpStatusCode.Conflict, "three_way_match_failed");
        Assert.Contains("order line billed 2.000 vs kept 1.000", refused.GetProperty("title").GetString()); // 3 + 1 - 2 credited
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-15")]
    public async Task Amounts_with_more_than_two_decimals_are_refused_and_change_nothing()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 1);
        var (_, other, _) = await data.ReceivedOrderAsync(quantity: 1);
        var invoice = await data.ApprovedInvoiceAsync(receipt);
        var second = await data.ApprovedInvoiceAsync(other);
        var before = await SettlementStateAsync(invoice.InvoiceId, second.InvoiceId);

        var credit = await CreditAsync(invoice.InvoiceId, NoteNo("CN-FINE"), 12.4735m, 2.4947m);
        var split = await data.Purchasing.PostWithKeyAsync("/api/supplier-payments", new
        {
            supplierId = BoardSupplier,
            paidOn = Today,
            paymentMethod = "EFT",
            currencyCode = "TRY",
            amount = 6.67m,
            allocations = new[] { new { invoiceId = invoice.InvoiceId, amount = 3.335m }, new { invoiceId = second.InvoiceId, amount = 3.335m } },
        });
        var payment = await data.PayAsync(invoice.InvoiceId, 10, paymentAmount: 10.001m);

        await credit.AssertProblemAsync(HttpStatusCode.BadRequest, "purchasing_amount_too_precise");
        await split.AssertProblemAsync(HttpStatusCode.BadRequest, "purchasing_amount_too_precise");
        await payment.AssertProblemAsync(HttpStatusCode.BadRequest, "purchasing_amount_too_precise");
        Assert.Equal(before, await SettlementStateAsync(invoice.InvoiceId, second.InvoiceId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-19")]
    public async Task A_refund_is_exactly_what_it_pays_back_and_a_refused_one_changes_nothing()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 1);
        var invoice = await data.ApprovedInvoiceAsync(receipt); // 1440.00
        await (await data.PayAsync(invoice.InvoiceId, 1440)).ReadAsync<PaymentDetails>();
        await (await CreditAsync(invoice.InvoiceId, NoteNo("CN-1"), 100, 20)).ReadAsync<CreditNoteDetails>(); // 120 overpaid
        var before = await SettlementStateAsync(invoice.InvoiceId);

        var larger = await data.PayAsync(invoice.InvoiceId, 120, type: "REFUND", paymentAmount: 150);
        var tooMuch = await data.PayAsync(invoice.InvoiceId, 150, type: "REFUND");
        var unchanged = await SettlementStateAsync(invoice.InvoiceId);
        var refund = await data.PayAsync(invoice.InvoiceId, 120, type: "REFUND");

        var problem = await larger.AssertProblemAsync(HttpStatusCode.Conflict, "refund_not_allocated");
        Assert.Contains("150", problem.GetProperty("title").GetString());
        await tooMuch.AssertProblemAsync(HttpStatusCode.Conflict, "refund_exceeds_overpaid");
        Assert.Equal(before, unchanged);
        Assert.Equal(120m, (await refund.ReadAsync<PaymentDetails>()).AllocatedAmount);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-19")]
    public async Task A_reversal_number_already_used_on_the_invoice_gets_the_next_one()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 1);
        var invoice = await data.ApprovedInvoiceAsync(receipt);
        var url = $"/api/supplier-invoices/{invoice.InvoiceId}/credit-notes";
        var note = await (await CreditAsync(invoice.InvoiceId, "CN-01", 100, 20)).ReadAsync<CreditNoteDetails>();
        var named = await (await CreditAsync(invoice.InvoiceId, "CN-01-R", 10, 2)).ReadAsync<CreditNoteDetails>();

        var reversal = await (await PostAsync($"{url}/{note.CreditNoteId}/reverse")).ReadAsync<CreditNoteDetails>();
        var reversalOfNamed = await (await PostAsync($"{url}/{named.CreditNoteId}/reverse")).ReadAsync<CreditNoteDetails>();

        Assert.Equal(("CN-01-R2", note.CreditNoteId), (reversal.CreditNoteNo, reversal.ReversesCreditNoteId));
        Assert.Equal("CN-01-R-R", reversalOfNamed.CreditNoteNo);
        Assert.Equal(0m, await api.QueryAsync<decimal>("SELECT credited_amount FROM purchasing.supplier_invoice WHERE invoice_id = $1", invoice.InvoiceId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-19")]
    public async Task Long_credit_note_numbers_are_kept_and_their_reversal_numbers_stay_unique_within_50_characters()
    {
        var (_, receipt, _) = await data.ReceivedOrderAsync(quantity: 1);
        var invoice = await data.ApprovedInvoiceAsync(receipt);
        var url = $"/api/supplier-invoices/{invoice.InvoiceId}/credit-notes";
        var no48 = "CN-" + new string('8', 45);
        var no47 = "CN-" + new string('7', 44);
        var note48 = await (await CreditAsync(invoice.InvoiceId, no48, 10, 2)).ReadAsync<CreditNoteDetails>();
        var note47 = await (await CreditAsync(invoice.InvoiceId, no47, 10, 2)).ReadAsync<CreditNoteDetails>();
        var tooLong = await CreditAsync(invoice.InvoiceId, "CN-" + new string('9', 46), 1, 0); // 49 characters
        // The 48-character note's first choice, no48-R (50), already taken, as imported data could do.
        await api.ExecuteAsync(
            """
            INSERT INTO purchasing.supplier_credit_note (credit_note_no, invoice_id, order_id, issued_on, reason, subtotal_amount, tax_amount, recorded_by)
            SELECT $1, invoice_id, order_id, issued_on, 'Imported', 0, 0, recorded_by FROM purchasing.supplier_invoice WHERE invoice_id = $2
            """, no48 + "-R", invoice.InvoiceId);

        var reversal48 = await (await PostAsync($"{url}/{note48.CreditNoteId}/reverse")).ReadAsync<CreditNoteDetails>();
        var reversal47 = await (await PostAsync($"{url}/{note47.CreditNoteId}/reverse")).ReadAsync<CreditNoteDetails>();

        Assert.Equal((48, 47), (note48.CreditNoteNo.Length, note47.CreditNoteNo.Length));
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Equal(no48[..47] + "-R2", reversal48.CreditNoteNo); // -R was taken; -R2 needs one character of the original
        Assert.Equal(no47 + "-R", reversal47.CreditNoteNo); // 49: fits as it is
        Assert.All(new[] { reversal48.CreditNoteNo, reversal47.CreditNoteNo }, n => Assert.InRange(n.Length, 1, 50));
        Assert.Equal(0L, await api.QueryAsync<long>(
            "SELECT count(*) - count(DISTINCT credit_note_no) FROM purchasing.supplier_credit_note WHERE invoice_id = $1", invoice.InvoiceId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task A_partial_credit_never_settles_a_return_so_the_replacement_is_paid_only_once_the_return_is_fully_credited()
    {
        var (order, receipt, location) = await data.ReceivedOrderAsync(quantity: 3);
        var first = await data.ApprovedInvoiceAsync(receipt); // bills all 3
        var returned = await (await ReturnAsync(receipt, 2, replacement: true)).ReadAsync<ReturnDetails>(); // worth 2400 + 480 tax
        var replacement = await (await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 2)).ReadAsync<ReceiptDetails>();
        var second = await (await data.RecordInvoiceAsync(order.OrderId, [Bill(replacement.Lines[0], 2)])).ReadAsync<InvoiceDetails>();
        var before = await SettlementStateAsync(first.InvoiceId, second.InvoiceId);

        var partialLinked = await CreditAsync(first.InvoiceId, NoteNo("CN-PART"), 1, 0, returned.ReturnId); // TRY 1 for a TRY 2,880 return
        var netOnly = await CreditAsync(first.InvoiceId, NoteNo("CN-NET"), 2400, 0, returned.ReturnId); // the net, but none of the 480 VAT
        var shortOnTax = await CreditAsync(first.InvoiceId, NoteNo("CN-TAX"), 2400, 479.99m, returned.ReturnId);
        var unchanged = await SettlementStateAsync(first.InvoiceId, second.InvoiceId);
        await (await CreditAsync(first.InvoiceId, NoteNo("CN-PART-2"), 1, 0)).ReadAsync<CreditNoteDetails>(); // allowed, but settles no return
        var approveAfterPartial = await PostAsync($"/api/supplier-invoices/{second.InvoiceId}/approve");
        var payAfterPartial = await data.PayAsync(second.InvoiceId, 100);
        await (await CreditAsync(first.InvoiceId, NoteNo("CN-FULL"), 2400, 480, returned.ReturnId)).ReadAsync<CreditNoteDetails>();
        var approved = await PostAsync($"/api/supplier-invoices/{second.InvoiceId}/approve");
        var paid = await data.PayAsync(second.InvoiceId, 100);

        var problem = await partialLinked.AssertProblemAsync(HttpStatusCode.Conflict, "credit_note_below_returns");
        Assert.Contains("2400.00", problem.GetProperty("title").GetString());
        var noTax = await netOnly.AssertProblemAsync(HttpStatusCode.Conflict, "credit_note_below_returns");
        Assert.Contains("480.00", noTax.GetProperty("title").GetString());
        await shortOnTax.AssertProblemAsync(HttpStatusCode.Conflict, "credit_note_below_returns");
        Assert.Equal(before, unchanged);
        await approveAfterPartial.AssertProblemAsync(HttpStatusCode.Conflict, "three_way_match_failed");
        await payAfterPartial.AssertProblemAsync(HttpStatusCode.Conflict, "invoice_not_approved");
        Assert.Equal("APPROVED", (await approved.ReadAsync<InvoiceDetails>()).Status);
        Assert.Equal(HttpStatusCode.Created, paid.StatusCode);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "PUR-12")]
    public async Task A_cancelled_invoices_tax_rate_never_decides_what_settles_a_return()
    {
        var order = await data.ApprovedOrderAsync(quantity: 6);
        var location = await data.NewLocationAsync();
        var returnedFrom = await (await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 3)).ReadAsync<ReceiptDetails>();
        var other = await (await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 3)).ReadAsync<ReceiptDetails>();
        var atZero = await (await data.RecordInvoiceAsync(order.OrderId, [new { receiptLineId = returnedFrom.Lines[0].ReceiptLineId, quantity = 3m, taxRate = 0m }]))
            .ReadAsync<InvoiceDetails>();
        await (await PostAsync($"/api/supplier-invoices/{atZero.InvoiceId}/cancel")).ReadAsync<InvoiceDetails>();
        await data.ApprovedInvoiceAsync(returnedFrom); // bills the same 3 at 20%
        var creditedOn = await data.ApprovedInvoiceAsync(other); // another invoice of the order, 4320.00
        var returned = await (await data.Purchasing.PostWithKeyAsync(
                $"/api/goods-receipts/{returnedFrom.ReceiptId}/lines/{returnedFrom.Lines[0].ReceiptLineId}/returns",
                new { quantity = 2, reason = "Scratched", replacementExpected = true }))
            .ReadAsync<ReturnDetails>();
        var url = $"/api/supplier-invoices/{creditedOn.InvoiceId}/credit-notes";

        var netOnly = await data.Purchasing.PostWithKeyAsync(url,
            new { creditNoteNo = NoteNo("CN-NET"), issuedOn = Today, reason = "Returned goods", subtotalAmount = 2400, taxAmount = 0, returnIds = new[] { returned.ReturnId } });
        var full = await data.Purchasing.PostWithKeyAsync(url,
            new { creditNoteNo = NoteNo("CN-FULL"), issuedOn = Today, reason = "Returned goods", subtotalAmount = 2400, taxAmount = 480, returnIds = new[] { returned.ReturnId } });

        await netOnly.AssertProblemAsync(HttpStatusCode.Conflict, "credit_note_below_returns");
        Assert.Equal([returned.ReturnId], (await full.ReadAsync<CreditNoteDetails>()).ReturnIds);
        await api.AssertConsistentAsync();
    }

    [Theory]
    [InlineData(2, 66.66, 13.33)] // per return 33.33 + 6.67 would want 13.34
    [InlineData(3, 99.99, 20.00)] // per return it would want 20.01, more than the 20.00 billed
    public async Task Returns_credited_together_are_settled_by_a_note_for_what_was_billed_without_a_cent_from_rounding(int count, decimal subtotal, decimal tax)
    {
        var (order, receipt, location) = await data.ReceivedOrderAsync(quantity: 3, unitPrice: 33.33m);
        var invoice = await data.ApprovedInvoiceAsync(receipt); // 99.99 + 20.00 VAT
        var returnIds = new List<int>();
        for (var i = 0; i < count; i++)
        {
            returnIds.Add((await (await ReturnAsync(receipt, 1, replacement: true)).ReadAsync<ReturnDetails>()).ReturnId);
        }
        var replacement = await (await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, count)).ReadAsync<ReceiptDetails>();
        var second = await (await data.RecordInvoiceAsync(order.OrderId, [Bill(replacement.Lines[0], count)])).ReadAsync<InvoiceDetails>();

        var credit = await CreditAsync(invoice.InvoiceId, NoteNo("CN-ROUND"), subtotal, tax, [.. returnIds]);
        var approved = await PostAsync($"/api/supplier-invoices/{second.InvoiceId}/approve");

        Assert.Equal(returnIds.Order(), (await credit.ReadAsync<CreditNoteDetails>()).ReturnIds.Order());
        Assert.Equal("APPROVED", (await approved.ReadAsync<InvoiceDetails>()).Status);
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task One_note_settles_returns_from_several_receipt_lines_for_what_their_lines_were_billed()
    {
        var order = await data.ApprovedOrderAsync(quantity: 3, unitPrice: 10.02m);
        var location = await data.NewLocationAsync();
        var receipts = new List<ReceiptDetails>();
        for (var i = 0; i < 3; i++)
        {
            receipts.Add(await (await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 1)).ReadAsync<ReceiptDetails>());
        }
        var invoice = await (await data.RecordInvoiceAsync(order.OrderId, [.. receipts.Select(r => Bill(r.Lines[0], 1))])).ReadAsync<InvoiceDetails>();
        await (await PostAsync($"/api/supplier-invoices/{invoice.InvoiceId}/approve")).ReadAsync<InvoiceDetails>();
        var returnIds = new List<int>();
        foreach (var receipt in receipts)
        {
            returnIds.Add((await (await ReturnAsync(receipt, 1, replacement: false)).ReadAsync<ReturnDetails>()).ReturnId);
        }

        var credit = await CreditAsync(invoice.InvoiceId, NoteNo("CN-3-LINES"), 30.06m, 6.00m, [.. returnIds]); // 3 x (10.02 + 2.00)

        Assert.Equal((30.06m, 6.00m), (invoice.SubtotalAmount, invoice.TaxAmount));
        Assert.Equal(returnIds.Order(), (await credit.ReadAsync<CreditNoteDetails>()).ReturnIds.Order());
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task A_returned_free_item_never_holds_up_paying_the_invoice()
    {
        var order = await (await data.Purchasing.PostAsJsonAsync("/api/purchase-orders", new
        {
            supplierId = BoardSupplier,
            expectedOn = Today.AddDays(7),
            lines = new[] { new { itemId = Board, quantity = 1m, unitPrice = (decimal?)BoardPrice }, new { itemId = Board, quantity = 1m, unitPrice = (decimal?)0m } },
        }, Cancel)).ReadAsync<OrderDetails>();
        await (await data.Purchasing.PostWithKeyAsync($"/api/purchase-orders/{order.OrderId}/approve", new { })).ReadAsync<OrderDetails>();
        var location = await data.NewLocationAsync();
        var receipt = await (await data.Purchasing.PostWithKeyAsync($"/api/purchase-orders/{order.OrderId}/receipts", new
        {
            locationId = location,
            deliveryNoteNo = "IRS-FREE",
            lines = order.Lines.Select(l => new { l.OrderLineId, acceptedQuantity = 1m, rejectedQuantity = 0m }).ToArray(),
        })).ReadAsync<ReceiptDetails>();
        var invoice = await (await data.RecordInvoiceAsync(order.OrderId, [.. receipt.Lines.Select(l => Bill(l, 1))])).ReadAsync<InvoiceDetails>();
        await (await PostAsync($"/api/supplier-invoices/{invoice.InvoiceId}/approve")).ReadAsync<InvoiceDetails>();
        var free = receipt.Lines.Single(l => l.OrderLineId == order.Lines.Single(o => o.UnitPrice == 0).OrderLineId);
        await (await data.Purchasing.PostWithKeyAsync($"/api/goods-receipts/{receipt.ReceiptId}/lines/{free.ReceiptLineId}/returns",
            new { quantity = 1m, reason = "Damaged", replacementExpected = false })).ReadAsync<ReturnDetails>();

        var paid = await data.PayAsync(invoice.InvoiceId, 1440);
        var match = await (await data.Purchasing.GetAsync($"/api/supplier-invoices/{invoice.InvoiceId}/three-way-match", Cancel)).ReadAsync<ThreeWayMatch>();

        Assert.Equal(1440m, invoice.TotalAmount);
        Assert.Equal(HttpStatusCode.Created, paid.StatusCode);
        Assert.True(match.Matched);
        await api.AssertConsistentAsync();
    }
}
