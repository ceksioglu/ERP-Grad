using System.Net.Http.Json;
using System.Net;
using Erp.IntegrationTests.Infrastructure;
using Erp.Sales.Features.Adjustments;
using Erp.Sales.Features.Invoices;
using Erp.Sales.Features.Orders;
using Erp.Sales.Features.Payments;
using Erp.Shared.Commands;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Sales;

public sealed class SalesAdjustmentTests(ErpApi api) : IClassFixture<ErpApi>
{
    private readonly HttpClient client = api.LoginAs(ErpRoles.Sales);
    private const string Orders = "/api/sales-orders";
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string No(string prefix) => (prefix + Guid.NewGuid().ToString("N"))[..24];

    [Fact, Trait("Rule", "SAL-17"), Trait("Rule", "SAL-18"), Trait("Rule", "SAL-19")]
    public async Task Billed_return_posts_one_credit_and_one_stock_movement_then_refunds_only_the_overpayment()
    {
        var sale = await CreateSaleAsync();
        var invoice = await BillAsync(sale, 2m);
        var path = InvoicePath(sale, invoice);
        using var paid = await client.PostWithKeyAsync(path + "/payments", new PaymentInput(No("PAY-"), Today, 160m));
        Assert.Equal(HttpStatusCode.Created, paid.StatusCode);

        var request = new CustomerReturnInput(No("CN-"), Today, "One unit returned", [new(sale.LineId, sale.LocationId, 1m)]);
        var key = Guid.NewGuid();
        using var post = await client.PostWithKeyAsync(path + "/returns", request, key);
        Assert.Equal(HttpStatusCode.Created, post.StatusCode);
        var returned = await post.ReadAsync<CreditPostingReceipt>();
        Assert.Equal((100m, 20m, 120m, -40m), (returned.CreditNote.SubtotalAmount,
            returned.CreditNote.TaxAmount, returned.CreditedAmount, returned.BalanceDue));
        var line = Assert.Single(returned.CreditNote.Returns);
        using var readBack = await client.GetAsync(post.Headers.Location, Ct);
        var readCredit = await readBack.ReadAsync<CreditNoteView>();
        Assert.Equal(returned.CreditNote.CreditNoteId, readCredit.CreditNoteId);
        Assert.Equal(line, Assert.Single(readCredit.Returns));
        using var replay = await client.PostWithKeyAsync(path + "/returns", request, key);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.True(replay.Headers.Contains(IdempotencyKey.ReplayedHeaderName));
        Assert.Equal(line.MovementId, Assert.Single((await replay.ReadAsync<CreditPostingReceipt>()).CreditNote.Returns).MovementId);

        var history = await StateAsync(sale, invoice);
        Assert.Equal((160m, 120m, 0m, 3m, 2m, 1m, 1L, 1L, 0L), history);
        Assert.Equal("SALE_RETURN", await api.QueryAsync<string>(
            "SELECT movement_type FROM inventory.stock_movement WHERE movement_id=$1", line.MovementId));
        Assert.Equal(8m, await api.QueryAsync<decimal>("SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id=$1 AND item_id=$2",
            sale.LocationId, sale.ItemId));

        using var tooMuch = await client.PostWithKeyAsync(path + "/refunds", new RefundInput(No("RF-"), Today, 40.01m));
        await tooMuch.AssertProblemAsync(HttpStatusCode.Conflict, "sales_refund_overpaid");
        Assert.Equal(history, await StateAsync(sale, invoice));
        var refundRequest = new RefundInput(No("RF-"), Today, 40m);
        var refundKey = Guid.NewGuid();
        using var refund = await client.PostWithKeyAsync(path + "/refunds", refundRequest, refundKey);
        Assert.Equal(HttpStatusCode.Created, refund.StatusCode);
        var receipt = await refund.ReadAsync<RefundReceipt>();
        Assert.Equal((40m, 40m, 0m), (receipt.Amount, receipt.RefundedAmount, receipt.BalanceDue));
        using var refundRead = await client.GetAsync(refund.Headers.Location, Ct);
        Assert.Equal(receipt, await refundRead.ReadAsync<RefundReceipt>());
        using var replayRefund = await client.PostWithKeyAsync(path + "/refunds", refundRequest, refundKey);
        Assert.Equal(receipt, await replayRefund.ReadAsync<RefundReceipt>());
        Assert.Equal((160m, 120m, 40m, 3m, 2m, 1m, 1L, 1L, 1L), await StateAsync(sale, invoice));
        using var morePay = await client.PostWithKeyAsync(path + "/payments", new PaymentInput(No("PAY-"), Today, 0.01m));
        await morePay.AssertProblemAsync(HttpStatusCode.Conflict, "sales_payment_over_balance");
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-17"), Trait("Rule", "SAL-18")]
    public async Task Returns_are_capped_per_invoice_line_even_with_other_shipments_and_bad_stock_rolls_back()
    {
        var sale = await CreateSaleAsync();
        var invoice = await BillAsync(sale, 1);
        var path = InvoicePath(sale, invoice);
        var before = await StateAsync(sale, invoice);

        using var aboveInvoice = await client.PostWithKeyAsync(path + "/returns",
            new CustomerReturnInput(No("CN-"), Today, "Too many", [new(sale.LineId, sale.LocationId, 2m)]));
        await aboveInvoice.AssertProblemAsync(HttpStatusCode.Conflict, "sales_return_over_quantity");
        Assert.Equal(before, await StateAsync(sale, invoice));

        using var badLocation = await client.PostWithKeyAsync(path + "/returns",
            new CustomerReturnInput(No("CN-"), Today, "Wrong stock location", [new(sale.LineId, int.MaxValue, 1m)]));
        Assert.False(badLocation.IsSuccessStatusCode);
        Assert.Equal(before, await StateAsync(sale, invoice));

        using var good = await client.PostWithKeyAsync(path + "/returns",
            new CustomerReturnInput(No("CN-"), Today, "Valid", [new(sale.LineId, sale.LocationId, 1m)]));
        Assert.Equal(HttpStatusCode.Created, good.StatusCode);
        using var repeat = await client.PostWithKeyAsync(path + "/returns",
            new CustomerReturnInput(No("CN-"), Today, "Already returned", [new(sale.LineId, sale.LocationId, 1m)]));
        await repeat.AssertProblemAsync(HttpStatusCode.Conflict, "sales_return_over_quantity");

        var second = await BillAsync(sale, 2m); // still-shipped and not previously billed goods remain billable
        Assert.Equal(240m, second.TotalAmount);
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-17"), Trait("Rule", "SAL-18")]
    public async Task Twenty_parallel_returns_never_exceed_the_invoiced_line_quantity()
    {
        var sale = await CreateSaleAsync(5m);
        var invoice = await BillAsync(sale, 5m);
        var path = InvoicePath(sale, invoice);
        var stockBefore = await api.QueryAsync<decimal>(
            "SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id=$1 AND item_id=$2",
            sale.LocationId, sale.ItemId);

        var responses = await Http.ParallelAsync(20, _ => client.PostWithKeyAsync(path + "/returns",
            new CustomerReturnInput(No("CN-"), Today, "One unit returned", [new(sale.LineId, sale.LocationId, 1m)])));
        try
        {
            foreach (var response in responses.Where(response => response.StatusCode != HttpStatusCode.Created))
                await response.AssertProblemAsync(HttpStatusCode.Conflict, "sales_return_over_quantity");
            Assert.Equal(5, responses.Count(response => response.StatusCode == HttpStatusCode.Created));
            Assert.Equal(15, responses.Count(response => response.StatusCode == HttpStatusCode.Conflict));
        }
        finally
        {
            foreach (var response in responses)
                response.Dispose();
        }

        Assert.Equal((0m, 600m, 0m, 5m, 5m, 5m, 5L, 5L, 0L), await StateAsync(sale, invoice));
        Assert.Equal(5m, await api.QueryAsync<decimal>(
            "SELECT coalesce(sum(quantity), 0) FROM sales.sales_return WHERE order_line_id=$1", sale.LineId));
        Assert.Equal(600m, await api.QueryAsync<decimal>(
            "SELECT coalesce(sum(subtotal_amount + tax_amount), 0) FROM sales.credit_note WHERE invoice_id=$1", invoice.InvoiceId));
        Assert.Equal(5L, await api.QueryAsync<long>(
            "SELECT count(*) FROM inventory.stock_movement WHERE location_id=$1 AND item_id=$2 AND movement_type='SALE_RETURN'",
            sale.LocationId, sale.ItemId));
        Assert.Equal(stockBefore + 5m, await api.QueryAsync<decimal>(
            "SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id=$1 AND item_id=$2",
            sale.LocationId, sale.ItemId));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-18")]
    public async Task Twenty_parallel_standalone_credits_never_exceed_the_invoice_total()
    {
        var sale = await CreateSaleAsync();
        var invoice = await BillAsync(sale, 1m);
        var path = InvoicePath(sale, invoice);
        var stockBefore = await api.QueryAsync<decimal>(
            "SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id=$1 AND item_id=$2",
            sale.LocationId, sale.ItemId);
        var movementsBefore = await api.QueryAsync<long>(
            "SELECT count(*) FROM inventory.stock_movement WHERE location_id=$1 AND item_id=$2",
            sale.LocationId, sale.ItemId);

        var responses = await Http.ParallelAsync(20, _ => client.PostWithKeyAsync(path + "/credit-notes",
            new CreditNoteInput(No("CN-"), Today, "Price adjustment", 25m, 5m)));
        try
        {
            foreach (var response in responses.Where(response => response.StatusCode != HttpStatusCode.Created))
                await response.AssertProblemAsync(HttpStatusCode.Conflict, "sales_credit_over_invoice");
            Assert.Equal(4, responses.Count(response => response.StatusCode == HttpStatusCode.Created));
            Assert.Equal(16, responses.Count(response => response.StatusCode == HttpStatusCode.Conflict));
        }
        finally
        {
            foreach (var response in responses)
                response.Dispose();
        }

        Assert.Equal((0m, 120m, 0m, 3m, 1m, 0m, 4L, 0L, 0L), await StateAsync(sale, invoice));
        Assert.Equal(120m, await api.QueryAsync<decimal>(
            "SELECT coalesce(sum(subtotal_amount + tax_amount), 0) FROM sales.credit_note WHERE invoice_id=$1", invoice.InvoiceId));
        Assert.Equal(movementsBefore, await api.QueryAsync<long>(
            "SELECT count(*) FROM inventory.stock_movement WHERE location_id=$1 AND item_id=$2",
            sale.LocationId, sale.ItemId));
        Assert.Equal(stockBefore, await api.QueryAsync<decimal>(
            "SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id=$1 AND item_id=$2",
            sale.LocationId, sale.ItemId));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-18"), Trait("Rule", "SAL-19")]
    public async Task Standalone_credit_has_no_stock_and_parallel_refunds_never_exceed_available_amount()
    {
        var sale = await CreateSaleAsync();
        var invoice = await BillAsync(sale, 1);
        var path = InvoicePath(sale, invoice);
        using var paid = await client.PostWithKeyAsync(path + "/payments", new PaymentInput(No("PAY-"), Today, 120m));
        Assert.Equal(HttpStatusCode.Created, paid.StatusCode);
        using var invalid = await client.PostWithKeyAsync(path + "/credit-notes",
            new CreditNoteInput(No("CN-"), Today, "Tax would exceed invoice tax", 10, 21));
        await invalid.AssertProblemAsync(HttpStatusCode.Conflict, "sales_credit_over_invoice");
        using var credit = await client.PostWithKeyAsync(path + "/credit-notes",
            new CreditNoteInput(No("CN-"), Today, "Price adjustment", 50, 10));
        Assert.Equal(HttpStatusCode.Created, credit.StatusCode);
        Assert.Empty((await credit.ReadAsync<CreditPostingReceipt>()).CreditNote.Returns);
        var results = await Http.ParallelAsync(4, _ => client.PostWithKeyAsync(path + "/refunds",
            new RefundInput(No("RF-"), Today, 30m)));
        Assert.Equal(2, results.Count(response => response.StatusCode == HttpStatusCode.Created));
        foreach (var response in results)
            using (response)
                if (response.StatusCode != HttpStatusCode.Created)
                    await response.AssertProblemAsync(HttpStatusCode.Conflict, "sales_refund_overpaid");
        Assert.Equal((120m, 60m, 60m, 3m, 1m, 0m, 1L, 0L, 2L), await StateAsync(sale, invoice));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-19")]
    public async Task Refund_reversal_preserves_the_ledger_and_restores_headroom_once()
    {
        var (sale, invoice, refund) = await SetupRefundReversalAsync();
        var path = InvoicePath(sale, invoice);
        var route = path + $"/refunds/{refund.PaymentId}/reverse";
        var reversalInput = new RefundReversalInput(No("RF-R-"), Today);
        var key = Guid.NewGuid();
        using var response = await client.PostWithKeyAsync(route, reversalInput, key);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var reversed = await response.ReadAsync<RefundReceipt>();
        Assert.Equal((refund.PaymentId, 25m, 0m, -60m),
            (reversed.ReversesPaymentId!.Value, reversed.Amount, reversed.RefundedAmount, reversed.BalanceDue));
        Assert.Equal(reversed, await (await client.GetAsync(response.Headers.Location, Ct)).ReadAsync<RefundReceipt>());
        using var replay = await client.PostWithKeyAsync(route, reversalInput, key);
        Assert.Equal(reversed, await replay.ReadAsync<RefundReceipt>());
        Assert.True(replay.Headers.Contains(IdempotencyKey.ReplayedHeaderName));
        using var duplicate = await client.PostWithKeyAsync(route, reversalInput with { PaymentNo = No("RF-R-") });
        await duplicate.AssertProblemAsync(HttpStatusCode.Conflict, "sales_payment_reversal_unavailable");
        using var reversalOfReversal = await client.PostWithKeyAsync(path + $"/refunds/{reversed.PaymentId}/reverse", reversalInput);
        Assert.Equal(HttpStatusCode.NotFound, reversalOfReversal.StatusCode);
        var data = await StateAsync(sale, invoice);
        Assert.Equal((120m, 60m, 0m), (data.Item1, data.Item2, data.Item3));
        Assert.Equal(1L, await api.QueryAsync<long>(
            "SELECT count(*) FROM sales.customer_payment WHERE payment_id=$1 AND payment_type='REFUND' AND amount=25 AND reverses_payment_id IS NULL", refund.PaymentId));
        Assert.Equal(1L, await api.QueryAsync<long>(
            "SELECT count(*) FROM sales.customer_payment WHERE reverses_payment_id=$1 AND payment_type='REFUND' AND amount=25", refund.PaymentId));
        using var excessive = await client.PostWithKeyAsync(path + "/refunds", new RefundInput(No("RF-"), Today, 60.01m));
        await excessive.AssertProblemAsync(HttpStatusCode.Conflict, "sales_refund_overpaid");
        using var realRefund = await client.PostWithKeyAsync(path + "/refunds", new RefundInput(No("RF-"), Today, 60m));
        Assert.Equal(0m, (await realRefund.ReadAsync<RefundReceipt>()).BalanceDue);
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-19")]
    public async Task Refund_reversal_refuses_wrong_scope_role_date_and_period_without_a_write()
    {
        var (sale, invoice, refund) = await SetupRefundReversalAsync();
        var route = InvoicePath(sale, invoice) + $"/refunds/{refund.PaymentId}/reverse";
        var input = new RefundReversalInput(No("RF-R-"), Today);
        var before = await StateAsync(sale, invoice);
        using var purchasing = api.LoginAs(ErpRoles.Purchasing);
        using var refusedRole = await purchasing.PostWithKeyAsync(route, input);
        Assert.Equal(HttpStatusCode.Forbidden, refusedRole.StatusCode);
        using var wrongOrder = await client.PostWithKeyAsync(
            $"{Orders}/{sale.OrderId + 1000}/invoices/{invoice.InvoiceId}/refunds/{refund.PaymentId}/reverse", input);
        Assert.Equal(HttpStatusCode.NotFound, wrongOrder.StatusCode);
        using var tooEarly = await client.PostWithKeyAsync(route, input with { PaidOn = Today.AddDays(-1) });
        await tooEarly.AssertProblemAsync(HttpStatusCode.BadRequest, "sales_adjustment_date");
        await api.ExecuteAsync("INSERT INTO core.closed_period (closed_through, closed_by) VALUES ($1, 1)", Today);
        try
        {
            using var closed = await client.PostWithKeyAsync(route, input);
            await closed.AssertProblemAsync(HttpStatusCode.Conflict, "posting_period_closed");
        }
        finally
        {
            await api.ExecuteAsync("DELETE FROM core.closed_period WHERE closed_through=$1", Today);
        }
        Assert.Equal(before, await StateAsync(sale, invoice));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-19")]
    public async Task Concurrent_refund_reversals_can_restore_the_same_headroom_only_once()
    {
        var (sale, invoice, refund) = await SetupRefundReversalAsync();
        var route = InvoicePath(sale, invoice) + $"/refunds/{refund.PaymentId}/reverse";
        var results = await Http.ParallelAsync(20,
            _ => client.PostWithKeyAsync(route, new RefundReversalInput(No("RF-R-"), Today)));
        Assert.Single(results, response => response.StatusCode == HttpStatusCode.Created);
        foreach (var response in results)
            using (response)
                if (response.StatusCode != HttpStatusCode.Created)
                    await response.AssertProblemAsync(HttpStatusCode.Conflict, "sales_payment_reversal_unavailable");
        Assert.Equal(0m, (await StateAsync(sale, invoice)).Item3);
        await api.AssertConsistentAsync();
    }

    private async Task<(Sale Sale, InvoiceView Invoice, RefundReceipt Refund)> SetupRefundReversalAsync()
    {
        var sale = await CreateSaleAsync();
        var invoice = await BillAsync(sale, 1m);
        var path = InvoicePath(sale, invoice);
        using var payment = await client.PostWithKeyAsync(path + "/payments", new PaymentInput(No("PAY-"), Today, 120m));
        Assert.Equal(HttpStatusCode.Created, payment.StatusCode);
        using var credit = await client.PostWithKeyAsync(path + "/credit-notes",
            new CreditNoteInput(No("CN-"), Today, "Financial credit", 50m, 10m));
        Assert.Equal(HttpStatusCode.Created, credit.StatusCode);
        using var refund = await client.PostWithKeyAsync(path + "/refunds", new RefundInput(No("RF-"), Today, 25m));
        return (sale, invoice, await refund.ReadAsync<RefundReceipt>());
    }

    [Fact, Trait("Rule", "SAL-17")]
    public async Task Unbilled_shipment_reversal_preserves_original_restock_once_and_blocks_billed_reversal()
    {
        var sale = await CreateSaleAsync();
        var request = new ShipmentReversalInput("Customer returned shipment before billing");
        var key = Guid.NewGuid();
        var route = $"{Orders}/{sale.OrderId}/shipments/{sale.ShipmentId}/reversal";
        using var reverse = await client.PostWithKeyAsync(route, request, key);
        Assert.Equal(HttpStatusCode.OK, reverse.StatusCode);
        var receipt = await reverse.ReadAsync<ShipmentReversalView>();
        using var replay = await client.PostWithKeyAsync(route, request, key);
        Assert.Equal(receipt, await replay.ReadAsync<ShipmentReversalView>());
        Assert.Equal(1L, await api.QueryAsync<long>(
            "SELECT count(*) FROM inventory.stock_movement WHERE reverses_movement_id=$1", sale.MovementId));
        Assert.Equal(1L, await api.QueryAsync<long>("SELECT count(*) FROM sales.shipment WHERE shipment_id=$1", sale.ShipmentId));
        Assert.Equal(0m, await api.QueryAsync<decimal>("SELECT shipped_quantity FROM sales.sales_order_line WHERE order_line_id=$1", sale.LineId));
        using var cannotBill = await client.PostWithKeyAsync($"{Orders}/{sale.OrderId}/invoices",
            new InvoiceInput(No("I-"), Today, Today, [new(sale.LineId, 1m)]));
        await cannotBill.AssertProblemAsync(HttpStatusCode.Conflict, "sales_invoice_over_shipped");

        var billed = await CreateSaleAsync();
        _ = await BillAsync(billed, 1);
        using var cannotReverse = await client.PostWithKeyAsync($"{Orders}/{billed.OrderId}/shipments/{billed.ShipmentId}/reversal", request);
        await cannotReverse.AssertProblemAsync(HttpStatusCode.Conflict, "sales_shipment_already_billed");
        Assert.Equal(0L, await api.QueryAsync<long>(
            "SELECT count(*) FROM inventory.stock_movement WHERE reverses_movement_id=$1", billed.MovementId));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-17"), Trait("Rule", "SAL-18")]
    public async Task Repeated_fractional_returns_sum_to_exact_billed_subtotal_and_tax()
    {
        var sale = await CreateSaleAsync(1m, 0.15m, useWeight: true);
        var invoice = await BillAsync(sale, 1m);
        var path = InvoicePath(sale, invoice);
        Assert.Equal(0.18m, invoice.TotalAmount);
        var parts = new[] { 0.333m, 0.333m, 0.334m };
        decimal net = 0, vat = 0;
        foreach (var part in parts)
        {
            using var response = await client.PostWithKeyAsync(path + "/returns",
                new CustomerReturnInput(No("CN-"), Today, "Partial return by weight", [new(sale.LineId, sale.LocationId, part)]));
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var receipt = await response.ReadAsync<CreditPostingReceipt>();
            net += receipt.CreditNote.SubtotalAmount;
            vat += receipt.CreditNote.TaxAmount;
        }
        Assert.Equal((0.15m, 0.03m), (net, vat));
        Assert.Equal((0m, 0.18m, 0m, 1m, 1m, 1m, 3L, 3L, 0L), await StateAsync(sale, invoice));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-17"), Trait("Rule", "SAL-18")]
    public async Task Duplicate_credit_document_rolls_back_the_already_staged_stock_and_counter_changes()
    {
        var sale = await CreateSaleAsync();
        var invoice = await BillAsync(sale, 3m);
        var path = InvoicePath(sale, invoice);
        var existing = No("CN-");
        using var credit = await client.PostWithKeyAsync(path + "/credit-notes", new CreditNoteInput(existing, Today, "Price cut", 1m, 0m));
        Assert.Equal(HttpStatusCode.Created, credit.StatusCode);
        var old = await StateAsync(sale, invoice);
        using var duplicate = await client.PostWithKeyAsync(path + "/returns",
            new CustomerReturnInput(existing, Today, "Duplicate number", [new(sale.LineId, sale.LocationId, 1m)]));
        await duplicate.AssertProblemAsync(HttpStatusCode.Conflict, "sales_credit_no_taken");
        Assert.Equal(old, await StateAsync(sale, invoice));
        Assert.Equal(0L, await api.QueryAsync<long>(
            "SELECT count(*) FROM inventory.stock_movement WHERE location_id=$1 AND movement_type='SALE_RETURN'", sale.LocationId));
        Assert.Equal(7m, await api.QueryAsync<decimal>(
            "SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id=$1 AND item_id=$2", sale.LocationId, sale.ItemId));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-17"), Trait("Rule", "SAL-18")]
    public async Task Split_invoices_have_separate_quantity_caps_and_a_credit_stays_on_its_own_order()
    {
        var sale = await CreateSaleAsync();
        var wrongOrder = await CreateSaleAsync();
        var first = await BillAsync(sale, 1m);
        var second = await BillAsync(sale, 2m);
        var request = new CustomerReturnInput(No("CN-"), Today, "One returned from second invoice", [new(sale.LineId, sale.LocationId, 1m)]);
        using var mismatch = await client.PostWithKeyAsync($"{Orders}/{wrongOrder.OrderId}/invoices/{second.InvoiceId}/returns", request);
        await mismatch.AssertProblemAsync(HttpStatusCode.NotFound, "sales_invoice_not_found");
        using var good = await client.PostWithKeyAsync(InvoicePath(sale, second) + "/returns", request);
        Assert.Equal(HttpStatusCode.Created, good.StatusCode);
        Assert.Equal(120m, (await good.ReadAsync<CreditPostingReceipt>()).CreditedAmount);
        Assert.Equal(0m, await api.QueryAsync<decimal>(
            "SELECT credited_amount FROM sales.customer_invoice WHERE invoice_id=$1", first.InvoiceId));

        var wrongQty = request with { CreditNoteNo = No("CN-"), Lines = [new(sale.LineId, sale.LocationId, 2m)] };
        using var over = await client.PostWithKeyAsync(InvoicePath(sale, second) + "/returns", wrongQty);
        await over.AssertProblemAsync(HttpStatusCode.Conflict, "sales_return_over_quantity");

        using var another = await client.PostWithKeyAsync(InvoicePath(sale, first) + "/returns",
            request with { CreditNoteNo = No("CN-"), Reason = "Separate invoice", });
        Assert.Equal(HttpStatusCode.Created, another.StatusCode);
        Assert.Equal(120m, (await another.ReadAsync<CreditPostingReceipt>()).CreditedAmount);
        Assert.Equal(2m, await api.QueryAsync<decimal>(
            "SELECT returned_quantity FROM sales.sales_order_line WHERE order_line_id=$1", sale.LineId));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-17")]
    public async Task Previously_returned_units_are_not_rebilled_if_their_old_invoice_was_cancelled()
    {
        var sale = await CreateSaleAsync();
        var invoice = await BillAsync(sale, 1m);
        var original = InvoicePath(sale, invoice);
        using var returned = await client.PostWithKeyAsync(original + "/returns",
            new CustomerReturnInput(No("CN-"), Today, "Original unit returned", [new(sale.LineId, sale.LocationId, 1m)]));
        Assert.Equal(HttpStatusCode.Created, returned.StatusCode);
        // Simulate an imported cancellation with a linked stock return; SAL-15 rejects that combination.
        await api.ExecuteAsync("""
            WITH cancelled AS (
                UPDATE sales.customer_invoice SET status='CANCELLED' WHERE invoice_id=$1 RETURNING invoice_id
            )
            UPDATE sales.sales_order_line SET invoiced_quantity=0
            WHERE order_line_id=$2 AND EXISTS (SELECT 1 FROM cancelled)
            """, invoice.InvoiceId, sale.LineId);
        using var rebill = await client.PostWithKeyAsync($"{Orders}/{sale.OrderId}/invoices",
            new InvoiceInput(No("I-"), Today, Today, [new(sale.LineId, 3m)]));
        await rebill.AssertProblemAsync(HttpStatusCode.Conflict, "sales_invoice_unsupported_shipment");
        Assert.Equal(1L, await api.QueryAsync<long>("SELECT count(*) FROM sales.customer_invoice WHERE order_id=$1", sale.OrderId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Refunded_return_prevents_reversal_that_would_invalidate_the_refund_without_changing_stock_or_credit()
    {
        var sale = await CreateSaleAsync();
        var invoice = await BillAsync(sale, 2m);
        var path = InvoicePath(sale, invoice);
        using var paid = await client.PostWithKeyAsync(path + "/payments", new PaymentInput(No("PAY-"), Today, 160m));
        Assert.Equal(HttpStatusCode.Created, paid.StatusCode);
        var paymentId = (await paid.ReadAsync<PaymentReceipt>()).Payment.PaymentId;
        using var returned = await client.PostWithKeyAsync(path + "/returns",
            new CustomerReturnInput(No("CN-"), Today, "One unit returned", [new(sale.LineId, sale.LocationId, 1m)]));
        Assert.Equal(HttpStatusCode.Created, returned.StatusCode);
        var credit = await returned.ReadAsync<CreditPostingReceipt>();
        Assert.Equal((120m, -40m), (credit.CreditedAmount, credit.BalanceDue));
        using var refunded = await client.PostWithKeyAsync(path + "/refunds", new RefundInput(No("RF-"), Today, 40m));
        Assert.Equal(HttpStatusCode.Created, refunded.StatusCode);
        Assert.Equal(0m, (await refunded.ReadAsync<RefundReceipt>()).BalanceDue);

        var rejectedKey = Guid.NewGuid();
        var reversal = new PaymentReversalInput(No("REV-"), Today);
        var reversePath = $"{path}/payments/{paymentId}/reverse";
        for (var retry = 0; retry < 2; retry++)
        {
            using var result = await client.PostWithKeyAsync(reversePath, reversal, rejectedKey);
            await result.AssertProblemAsync(HttpStatusCode.Conflict, "sales_payment_reversal_unavailable");
        }
        Assert.Equal((160m, 120m, 40m, 3m, 2m, 1m, 1L, 1L, 1L), await StateAsync(sale, invoice));
        Assert.Equal(2L, await api.QueryAsync<long>("SELECT count(*) FROM sales.customer_payment WHERE invoice_id=$1", invoice.InvoiceId));
        Assert.Equal(0L, await api.QueryAsync<long>(
            "SELECT count(*) FROM sales.customer_payment WHERE reverses_payment_id=$1", paymentId));
        Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM api.idempotency_key WHERE key=$1", rejectedKey));
        await AssertUnchangedReturnAsync(sale, credit);
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Reversal_before_return_lowers_refund_cap_and_both_successful_requests_replay_once()
    {
        var sale = await CreateSaleAsync();
        var invoice = await BillAsync(sale, 2m);
        var path = InvoicePath(sale, invoice);
        using var paid = await client.PostWithKeyAsync(path + "/payments", new PaymentInput(No("PAY-"), Today, 160m));
        Assert.Equal(HttpStatusCode.Created, paid.StatusCode);
        using var correction = await client.PostWithKeyAsync(path + "/payments", new PaymentInput(No("PAY-"), Today, 40m));
        Assert.Equal(HttpStatusCode.Created, correction.StatusCode);
        var correctionId = (await correction.ReadAsync<PaymentReceipt>()).Payment.PaymentId;
        var reversal = new PaymentReversalInput(No("REV-"), Today);
        var reversePath = $"{path}/payments/{correctionId}/reverse";
        var reverseKey = Guid.NewGuid();
        using var reversed = await client.PostWithKeyAsync(reversePath, reversal, reverseKey);
        Assert.Equal(HttpStatusCode.Created, reversed.StatusCode);
        var reverseReceipt = await reversed.ReadAsync<PaymentReceipt>();
        Assert.Equal((160m, 80m), (reverseReceipt.PaidAmount, reverseReceipt.BalanceDue));
        using var replayReverse = await client.PostWithKeyAsync(reversePath, reversal, reverseKey);
        Assert.Equal(reverseReceipt, await replayReverse.ReadAsync<PaymentReceipt>());
        Assert.True(replayReverse.Headers.Contains(IdempotencyKey.ReplayedHeaderName));

        using var returned = await client.PostWithKeyAsync(path + "/returns",
            new CustomerReturnInput(No("CN-"), Today, "One unit returned", [new(sale.LineId, sale.LocationId, 1m)]));
        Assert.Equal(HttpStatusCode.Created, returned.StatusCode);
        var credit = await returned.ReadAsync<CreditPostingReceipt>();
        Assert.Equal((120m, -40m), (credit.CreditedAmount, credit.BalanceDue));
        using var over = await client.PostWithKeyAsync(path + "/refunds", new RefundInput(No("RF-"), Today, 40.01m));
        await over.AssertProblemAsync(HttpStatusCode.Conflict, "sales_refund_overpaid");
        Assert.Equal((160m, 120m, 0m, 3m, 2m, 1m, 1L, 1L, 0L), await StateAsync(sale, invoice));
        var refund = new RefundInput(No("RF-"), Today, 40m);
        var refundKey = Guid.NewGuid();
        using var posted = await client.PostWithKeyAsync(path + "/refunds", refund, refundKey);
        Assert.Equal(HttpStatusCode.Created, posted.StatusCode);
        var receipt = await posted.ReadAsync<RefundReceipt>();
        Assert.Equal(0m, receipt.BalanceDue);
        using var replayRefund = await client.PostWithKeyAsync(path + "/refunds", refund, refundKey);
        Assert.True(replayRefund.Headers.Contains(IdempotencyKey.ReplayedHeaderName));
        Assert.Equal(receipt, await replayRefund.ReadAsync<RefundReceipt>());

        Assert.Equal((160m, 120m, 40m, 3m, 2m, 1m, 1L, 1L, 1L), await StateAsync(sale, invoice));
        Assert.Equal(4L, await api.QueryAsync<long>("SELECT count(*) FROM sales.customer_payment WHERE invoice_id=$1", invoice.InvoiceId));
        Assert.Equal(1L, await api.QueryAsync<long>(
            "SELECT count(*) FROM sales.customer_payment WHERE reverses_payment_id=$1", correctionId));
        await AssertUnchangedReturnAsync(sale, credit);
        await api.AssertConsistentAsync();
    }

    private async Task AssertUnchangedReturnAsync(Sale sale, CreditPostingReceipt credit)
    {
        var line = Assert.Single(credit.CreditNote.Returns);
        Assert.Equal(1L, await api.QueryAsync<long>(
            "SELECT count(*) FROM sales.sales_return WHERE credit_note_id=$1 AND movement_id=$2 AND quantity=1",
            credit.CreditNote.CreditNoteId, line.MovementId));
        Assert.Equal(120m, await api.QueryAsync<decimal>(
            "SELECT subtotal_amount + tax_amount FROM sales.credit_note WHERE credit_note_id=$1", credit.CreditNote.CreditNoteId));
        Assert.Equal(1L, await api.QueryAsync<long>(
            "SELECT count(*) FROM inventory.stock_movement WHERE location_id=$1 AND item_id=$2 AND movement_type='SALE_RETURN'",
            sale.LocationId, sale.ItemId));
        Assert.Equal(8m, await api.QueryAsync<decimal>(
            "SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id=$1 AND item_id=$2", sale.LocationId, sale.ItemId));
    }

    private static string InvoicePath(Sale sale, InvoiceView invoice)
        => $"{Orders}/{sale.OrderId}/invoices/{invoice.InvoiceId}";

    [Fact, Trait("Rule", "SAL-15")]
    public async Task Cancelling_a_fully_credited_invoice_restores_only_its_quantity_once()
    {
        var sale = await CreateSaleAsync();
        var invoice = await BillAsync(sale, 2m);
        var other = await BillAsync(sale, 1m);
        var path = InvoicePath(sale, invoice);
        using var premature = await client.PostWithKeyAsync(path + "/cancel", new { });
        await premature.AssertProblemAsync(HttpStatusCode.Conflict, "sales_invoice_cancel_requires_full_credit");
        using var credit = await client.PostWithKeyAsync(path + "/credit-notes",
            new CreditNoteInput(No("CN-"), Today, "Replace invoice", 200m, 40m));
        await credit.ReadAsync<CreditPostingReceipt>();
        var key = Guid.NewGuid();
        using var cancel = await client.PostWithKeyAsync(path + "/cancel", new { }, key);
        var cancelled = await cancel.ReadAsync<InvoiceView>();
        Assert.Equal(("CANCELLED", 240m, 0m), (cancelled.Status, cancelled.CreditedAmount, cancelled.BalanceDue));
        using var replay = await client.PostWithKeyAsync(path + "/cancel", new { }, key);
        Assert.True(replay.Headers.Contains(IdempotencyKey.ReplayedHeaderName));
        using var repeat = await client.PostWithKeyAsync(path + "/cancel", new { });
        await repeat.AssertProblemAsync(HttpStatusCode.Conflict, "sales_payment_invoice_not_issued");
        Assert.Equal(1m, await api.QueryAsync<decimal>(
            "SELECT invoiced_quantity FROM sales.sales_order_line WHERE order_line_id=$1", sale.LineId));
        var replacement = await BillAsync(sale, 2m);
        Assert.NotEqual(invoice.InvoiceId, replacement.InvoiceId);
        Assert.NotEqual(other.InvoiceId, replacement.InvoiceId);
        Assert.Equal(3m, await api.QueryAsync<decimal>(
            "SELECT invoiced_quantity FROM sales.sales_order_line WHERE order_line_id=$1", sale.LineId));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-15"), Trait("Rule", "SAL-17")]
    public async Task Cancelled_invoice_rejects_shipment_reversal_but_replacement_accepts_return()
    {
        var sale = await CreateSaleAsync();
        var invoice = await BillAsync(sale, 1m);
        var path = InvoicePath(sale, invoice);
        using var credit = await client.PostWithKeyAsync(path + "/credit-notes",
            new CreditNoteInput(No("CN-"), Today, "Replace invoice", 100m, 20m));
        await credit.ReadAsync<CreditPostingReceipt>();
        using var cancel = await client.PostWithKeyAsync(path + "/cancel", new { });
        Assert.Equal("CANCELLED", (await cancel.ReadAsync<InvoiceView>()).Status);
        var before = await StateAsync(sale, invoice);
        using var reversal = await client.PostWithKeyAsync(
            $"{Orders}/{sale.OrderId}/shipments/{sale.ShipmentId}/reversal",
            new ShipmentReversalInput("Return following invoice cancellation"));
        await reversal.AssertProblemAsync(HttpStatusCode.Conflict, "sales_shipment_already_billed");
        Assert.Equal(before, await StateAsync(sale, invoice));
        var replacement = await BillAsync(sale, 1m);
        var request = new CustomerReturnInput(No("CN-"), Today, "Returned after replacement",
            [new(sale.LineId, sale.LocationId, 1m)]);
        using var denied = await client.PostWithKeyAsync(path + "/returns", request);
        await denied.AssertProblemAsync(HttpStatusCode.Conflict, "sales_payment_invoice_not_issued");
        using var posted = await client.PostWithKeyAsync(InvoicePath(sale, replacement) + "/returns", request);
        Assert.Equal(HttpStatusCode.Created, posted.StatusCode);
        var result = await posted.ReadAsync<CreditPostingReceipt>();
        Assert.Single(result.CreditNote.Returns);
        Assert.Equal((replacement.InvoiceId, 100m, 20m), (result.CreditNote.InvoiceId,
            result.CreditNote.SubtotalAmount, result.CreditNote.TaxAmount));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-15")]
    public async Task Credit_reversal_is_append_only_and_replays_without_changing_stock()
    {
        var sale = await CreateSaleAsync();
        var invoice = await BillAsync(sale, 2m);
        var path = InvoicePath(sale, invoice);
        using var credit = await client.PostWithKeyAsync(path + "/credit-notes",
            new CreditNoteInput(No("CN-"), Today, "Wrong financial credit", 100m, 20m));
        var original = (await credit.ReadAsync<CreditPostingReceipt>()).CreditNote;
        var request = new ReverseCreditNoteInput(No("CN-R-"), "Correct credit");
        var key = Guid.NewGuid();
        var reverse = path + $"/credit-notes/{original.CreditNoteId}/reversal";
        using var response = await client.PostWithKeyAsync(reverse, request, key);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var result = await response.ReadAsync<CreditPostingReceipt>();
        Assert.Equal((original.CreditNoteId, 100m, 20m, 0m, 240m),
            (result.CreditNote.ReversesCreditNoteId, result.CreditNote.SubtotalAmount, result.CreditNote.TaxAmount,
                result.CreditedAmount, result.BalanceDue));
        using var replay = await client.PostWithKeyAsync(reverse, request, key);
        Assert.True(replay.Headers.Contains(IdempotencyKey.ReplayedHeaderName));
        Assert.Equal(result.CreditNote.CreditNoteId, (await replay.ReadAsync<CreditPostingReceipt>()).CreditNote.CreditNoteId);
        using var duplicate = await client.PostWithKeyAsync(reverse, new ReverseCreditNoteInput(No("CN-R-"), "New key"));
        await duplicate.AssertProblemAsync(HttpStatusCode.Conflict, "sales_credit_reversal_unavailable");
        Assert.Equal((0m, 0m, 0m, 3m, 2m, 0m, 2L, 0L, 0L), await StateAsync(sale, invoice));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-15")]
    public async Task Corrections_cannot_unsettle_an_existing_stock_return()
    {
        var sale = await CreateSaleAsync();
        var invoice = await BillAsync(sale, 1m);
        var path = InvoicePath(sale, invoice);
        using var post = await client.PostWithKeyAsync(path + "/returns",
            new CustomerReturnInput(No("RT-"), Today, "Returned", [new(sale.LineId, sale.LocationId, 1m)]));
        var note = (await post.ReadAsync<CreditPostingReceipt>()).CreditNote;
        var before = await StateAsync(sale, invoice);
        using var cancel = await client.PostWithKeyAsync(path + "/cancel", new { });
        await cancel.AssertProblemAsync(HttpStatusCode.Conflict, "sales_invoice_correction_has_return");
        using var reverse = await client.PostWithKeyAsync(path + $"/credit-notes/{note.CreditNoteId}/reversal",
            new ReverseCreditNoteInput(No("CN-R-"), "Correction"));
        await reverse.AssertProblemAsync(HttpStatusCode.Conflict, "sales_invoice_correction_has_return");
        Assert.Equal(before, await StateAsync(sale, invoice));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-15")]
    public async Task Cancel_and_reverse_do_not_change_cash_or_allow_an_unsupported_refund()
    {
        var sale = await CreateSaleAsync();
        var invoice = await BillAsync(sale, 1m);
        var path = InvoicePath(sale, invoice);
        using var payment = await client.PostWithKeyAsync(path + "/payments", new PaymentInput(No("PAY-"), Today, 120m));
        Assert.Equal(HttpStatusCode.Created, payment.StatusCode);
        using var credit = await client.PostWithKeyAsync(path + "/credit-notes",
            new CreditNoteInput(No("CN-"), Today, "Financial credit", 100m, 20m));
        var id = (await credit.ReadAsync<CreditPostingReceipt>()).CreditNote.CreditNoteId;
        using var refund = await client.PostWithKeyAsync(path + "/refunds", new RefundInput(No("RF-"), Today, 25m));
        Assert.Equal(HttpStatusCode.Created, refund.StatusCode);
        var before = await StateAsync(sale, invoice);
        using var cancel = await client.PostWithKeyAsync(path + "/cancel", new { });
        await cancel.AssertProblemAsync(HttpStatusCode.Conflict, "sales_invoice_cancel_has_payments");
        using var reverse = await client.PostWithKeyAsync(path + $"/credit-notes/{id}/reversal",
            new ReverseCreditNoteInput(No("CN-R-"), "Correction"));
        await reverse.AssertProblemAsync(HttpStatusCode.Conflict, "sales_credit_reversal_leaves_refund");
        Assert.Equal(before, await StateAsync(sale, invoice));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-15")]
    public async Task Closed_period_rejects_invoice_cancellation_and_rolls_back_line_restoration()
    {
        var sale = await CreateSaleAsync();
        var invoice = await BillAsync(sale, 1m);
        var path = InvoicePath(sale, invoice);
        using var credit = await client.PostWithKeyAsync(path + "/credit-notes",
            new CreditNoteInput(No("CN-"), Today, "Financial credit", 100m, 20m));
        await credit.ReadAsync<CreditPostingReceipt>();
        var before = await StateAsync(sale, invoice);
        // This synthetic cutoff exercises the commit check, since the real Admin API does not close today.
        await api.ExecuteAsync("INSERT INTO core.closed_period (closed_through, closed_by) VALUES ($1, 1)", Today);
        try
        {
            using var cancel = await client.PostWithKeyAsync(path + "/cancel", new { });
            await cancel.AssertProblemAsync(HttpStatusCode.Conflict, "posting_period_closed");
            Assert.Equal(before, await StateAsync(sale, invoice));
            Assert.Equal("ISSUED", await api.QueryAsync<string>(
                "SELECT status FROM sales.customer_invoice WHERE invoice_id=$1", invoice.InvoiceId));
        }
        finally
        {
            await api.ExecuteAsync("DELETE FROM core.closed_period WHERE closed_through=$1", Today);
        }
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-15")]
    public async Task Twenty_distinct_cancel_keys_can_restore_the_same_invoice_quantity_only_once()
    {
        var sale = await CreateSaleAsync();
        var invoice = await BillAsync(sale, 2m);
        var other = await BillAsync(sale, 1m);
        var path = InvoicePath(sale, invoice);
        using var credit = await client.PostWithKeyAsync(path + "/credit-notes",
            new CreditNoteInput(No("CN-"), Today, "Replace invoice", 200m, 40m));
        await credit.ReadAsync<CreditPostingReceipt>();
        var attempts = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => client.PostWithKeyAsync(path + "/cancel", new { }, Guid.NewGuid())));
        try
        {
            var accepted = Assert.Single(attempts, reply => reply.IsSuccessStatusCode);
            Assert.Equal("CANCELLED", (await accepted.ReadAsync<InvoiceView>()).Status);
            foreach (var reply in attempts.Where(reply => reply != accepted))
                await reply.AssertProblemAsync(HttpStatusCode.Conflict, "sales_payment_invoice_not_issued");
            Assert.Equal(1m, await api.QueryAsync<decimal>(
                "SELECT invoiced_quantity FROM sales.sales_order_line WHERE order_line_id=$1", sale.LineId));
            Assert.Equal("ISSUED", await api.QueryAsync<string>(
                "SELECT status FROM sales.customer_invoice WHERE invoice_id=$1", other.InvoiceId));
            await api.AssertConsistentAsync();
        }
        finally
        {
            foreach (var reply in attempts) reply.Dispose();
        }
    }

    [Fact, Trait("Rule", "SAL-15")]
    public async Task Twenty_distinct_reversal_keys_can_append_only_one_matching_credit_reversal()
    {
        var sale = await CreateSaleAsync();
        var invoice = await BillAsync(sale, 2m);
        var path = InvoicePath(sale, invoice);
        using var credit = await client.PostWithKeyAsync(path + "/credit-notes",
            new CreditNoteInput(No("CN-"), Today, "Mistaken financial credit", 100m, 20m));
        var note = (await credit.ReadAsync<CreditPostingReceipt>()).CreditNote;
        var before = await StateAsync(sale, invoice);
        var reverse = path + $"/credit-notes/{note.CreditNoteId}/reversal";
        var attempts = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => client.PostWithKeyAsync(reverse, new ReverseCreditNoteInput(No("CN-R-"), "Correction"), Guid.NewGuid())));
        try
        {
            var accepted = Assert.Single(attempts, reply => reply.IsSuccessStatusCode);
            Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
            foreach (var reply in attempts.Where(reply => reply != accepted))
                await reply.AssertProblemAsync(HttpStatusCode.Conflict, "sales_credit_reversal_unavailable");
            var result = await accepted.ReadAsync<CreditPostingReceipt>();
            Assert.Equal((note.CreditNoteId, 0m, 240m),
                (result.CreditNote.ReversesCreditNoteId, result.CreditedAmount, result.BalanceDue));
            Assert.Equal(1L, await api.QueryAsync<long>(
                "SELECT count(*) FROM sales.credit_note WHERE reverses_credit_note_id=$1", note.CreditNoteId));
            Assert.Equal((0m, 0m, 0m, before.Shipped, before.Invoiced, 0m, before.Notes + 1, 0L, 0L),
                await StateAsync(sale, invoice));
            await api.AssertConsistentAsync();
        }
        finally
        {
            foreach (var reply in attempts) reply.Dispose();
        }
    }

    private async Task<InvoiceView> BillAsync(Sale sale, decimal quantity)
    {
        using var response = await client.PostWithKeyAsync($"{Orders}/{sale.OrderId}/invoices",
            new InvoiceInput(No("I-"), Today, Today, [new(sale.LineId, quantity)]));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadAsync<InvoiceView>();
    }

    [Fact, Trait("Rule", "SAL-17"), Trait("Rule", "SAL-18"), Trait("Rule", "SAL-19")]
    public async Task Refunded_discount_leaves_only_the_uncredited_net_and_tax_for_the_return()
    {
        var sale = await CreateSaleAsync(1m);
        var invoice = await BillAsync(sale, 1m);
        var path = InvoicePath(sale, invoice);
        using var paid = await client.PostWithKeyAsync(path + "/payments", new PaymentInput(No("PAY-"), Today, 120m));
        Assert.Equal(HttpStatusCode.Created, paid.StatusCode);
        using var discount = await client.PostWithKeyAsync(path + "/credit-notes",
            new CreditNoteInput(No("CN-"), Today, "Prior discount", 10m, 2m));
        var credited = await discount.ReadAsync<CreditPostingReceipt>();
        Assert.Equal(12m, credited.CreditedAmount);
        using var discountRefund = await client.PostWithKeyAsync(path + "/refunds", new RefundInput(No("RF-"), Today, 12m));
        var firstRefund = await discountRefund.ReadAsync<RefundReceipt>();
        Assert.Equal((12m, 0m), (firstRefund.RefundedAmount, firstRefund.BalanceDue));

        var request = new CustomerReturnInput(No("CN-"), Today, "Customer returned the goods",
            [new(sale.LineId, sale.LocationId, 1m)]);
        var key = Guid.NewGuid();
        using var returned = await client.PostWithKeyAsync(path + "/returns", request, key);
        Assert.Equal(HttpStatusCode.Created, returned.StatusCode);
        var result = await returned.ReadAsync<CreditPostingReceipt>();
        Assert.Equal((90m, 18m, 120m, -108m), (result.CreditNote.SubtotalAmount, result.CreditNote.TaxAmount,
            result.CreditedAmount, result.BalanceDue));
        var line = Assert.Single(result.CreditNote.Returns);
        using var read = await client.GetAsync(returned.Headers.Location, Ct);
        Assert.Equal(line, Assert.Single((await read.ReadAsync<CreditNoteView>()).Returns));
        using var replay = await client.PostWithKeyAsync(path + "/returns", request, key);
        Assert.True(replay.Headers.Contains(IdempotencyKey.ReplayedHeaderName));
        Assert.Equal(line, Assert.Single((await replay.ReadAsync<CreditPostingReceipt>()).CreditNote.Returns));
        Assert.Equal("SALE_RETURN", await api.QueryAsync<string>(
            "SELECT movement_type FROM inventory.stock_movement WHERE movement_id=$1", line.MovementId));
        Assert.Equal(10m, await api.QueryAsync<decimal>(
            "SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id=$1 AND item_id=$2", sale.LocationId, sale.ItemId));
        Assert.Equal((120m, 120m, 12m, 1m, 1m, 1m, 2L, 1L, 1L), await StateAsync(sale, invoice));

        using var tooMuch = await client.PostWithKeyAsync(path + "/refunds", new RefundInput(No("RF-"), Today, 108.01m));
        await tooMuch.AssertProblemAsync(HttpStatusCode.Conflict, "sales_refund_overpaid");
        using var remaining = await client.PostWithKeyAsync(path + "/refunds", new RefundInput(No("RF-"), Today, 108m));
        var refund = await remaining.ReadAsync<RefundReceipt>();
        Assert.Equal((108m, 120m, 0m), (refund.Amount, refund.RefundedAmount, refund.BalanceDue));
        Assert.Equal((120m, 120m, 120m, 1m, 1m, 1m, 2L, 1L, 2L), await StateAsync(sale, invoice));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-17"), Trait("Rule", "SAL-18")]
    public async Task Partial_returns_cap_net_and_vat_separately_and_keep_zero_value_stock_auditable()
    {
        var sale = await CreateSaleAsync(3m, 100m);
        var invoice = await BillAsync(sale, 3m);
        var path = InvoicePath(sale, invoice);
        using var discount = await client.PostWithKeyAsync(path + "/credit-notes",
            new CreditNoteInput(No("CN-"), Today, "Invoice allowance", 175m, 49m));
        Assert.Equal(HttpStatusCode.Created, discount.StatusCode);

        async Task<CreditPostingReceipt> ReturnUnit()
        {
            using var response = await client.PostWithKeyAsync(path + "/returns",
                new CustomerReturnInput(No("CN-"), Today, "Partial physical return", [new(sale.LineId, sale.LocationId, 1m)]));
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return await response.ReadAsync<CreditPostingReceipt>();
        }

        var first = await ReturnUnit();
        var second = await ReturnUnit();
        var third = await ReturnUnit();
        Assert.Equal((100m, 11m), (first.CreditNote.SubtotalAmount, first.CreditNote.TaxAmount));
        Assert.Equal((25m, 0m), (second.CreditNote.SubtotalAmount, second.CreditNote.TaxAmount));
        Assert.Equal((0m, 0m, 360m, 0m), (third.CreditNote.SubtotalAmount, third.CreditNote.TaxAmount,
            third.CreditedAmount, third.BalanceDue));
        var movementIds = new[] { first, second, third }.Select(row => Assert.Single(row.CreditNote.Returns).MovementId);
        Assert.Equal(3, movementIds.Distinct().Count());
        Assert.Equal((0m, 360m, 0m, 3m, 3m, 3m, 4L, 3L, 0L), await StateAsync(sale, invoice));
        Assert.Equal(10m, await api.QueryAsync<decimal>(
            "SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id=$1 AND item_id=$2", sale.LocationId, sale.ItemId));
        using var over = await client.PostWithKeyAsync(path + "/returns",
            new CustomerReturnInput(No("CN-"), Today, "Already returned", [new(sale.LineId, sale.LocationId, 1m)]));
        await over.AssertProblemAsync(HttpStatusCode.Conflict, "sales_return_over_quantity");
        using var noRefund = await client.PostWithKeyAsync(path + "/refunds", new RefundInput(No("RF-"), Today, 0.01m));
        await noRefund.AssertProblemAsync(HttpStatusCode.Conflict, "sales_refund_overpaid");
        await api.AssertConsistentAsync();
    }

    [Theory, Trait("Rule", "SAL-15"), Trait("Rule", "SAL-17"), Trait("Rule", "SAL-18")]
    [InlineData(1, 10, 2, 1, 90, 18)]
    [InlineData(3, 150, 0, 2, 150, 40)] // net capped, VAT still fully credited
    [InlineData(3, 0, 30, 2, 200, 30)] // VAT capped, net still fully credited
    [InlineData(1, 100, 20, 1, 0, 0)] // physical movement needs an auditable, zero-valued note
    public async Task Reversing_a_discount_cannot_leave_returned_goods_uncredited(
        int billed, int netDiscount, int taxDiscount, int returned, int netCredit, int taxCredit)
    {
        var sale = await CreateSaleAsync(billed);
        var invoice = await BillAsync(sale, billed);
        var path = InvoicePath(sale, invoice);
        using var discount = await client.PostWithKeyAsync(path + "/credit-notes",
            new CreditNoteInput(No("CN-"), Today, "Correct the price", netDiscount, taxDiscount));
        var original = (await discount.ReadAsync<CreditPostingReceipt>()).CreditNote;
        using var goods = await client.PostWithKeyAsync(path + "/returns",
            new CustomerReturnInput(No("CN-"), Today, "Goods came back", [new(sale.LineId, sale.LocationId, returned)]));
        var physical = await goods.ReadAsync<CreditPostingReceipt>();
        Assert.Equal(((decimal)netCredit, (decimal)taxCredit),
            (physical.CreditNote.SubtotalAmount, physical.CreditNote.TaxAmount));
        var returnLine = Assert.Single(physical.CreditNote.Returns);
        var before = await StateAsync(sale, invoice);

        var reversePath = path + $"/credit-notes/{original.CreditNoteId}/reversal";
        using var reverse = await client.PostWithKeyAsync(reversePath, new ReverseCreditNoteInput(No("CN-R-"), "Undo discount"));
        await reverse.AssertProblemAsync(HttpStatusCode.Conflict, "sales_credit_reversal_leaves_return_short");
        Assert.Equal(before, await StateAsync(sale, invoice));
        Assert.Equal(0L, await api.QueryAsync<long>(
            "SELECT count(*) FROM sales.credit_note WHERE reverses_credit_note_id=$1", original.CreditNoteId));
        Assert.Equal(1L, await api.QueryAsync<long>(
            "SELECT count(*) FROM sales.sales_return WHERE credit_note_id=$1 AND movement_id=$2 AND quantity=$3",
            physical.CreditNote.CreditNoteId, returnLine.MovementId, (decimal)returned));

        if (billed == returned)
        {
            Assert.Equal(0m, physical.BalanceDue);
            using var payment = await client.PostWithKeyAsync(path + "/payments",
                new PaymentInput(No("PAY-"), Today, netDiscount + taxDiscount));
            await payment.AssertProblemAsync(HttpStatusCode.Conflict, "sales_payment_over_balance");
            Assert.Equal(before, await StateAsync(sale, invoice));
        }

        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-15"), Trait("Rule", "SAL-17"), Trait("Rule", "SAL-18")]
    public async Task A_discount_reversal_can_leave_a_fully_covered_partial_return_unchanged()
    {
        var sale = await CreateSaleAsync(2m);
        var invoice = await BillAsync(sale, 2m);
        var path = InvoicePath(sale, invoice);
        using var discount = await client.PostWithKeyAsync(path + "/credit-notes",
            new CreditNoteInput(No("CN-"), Today, "Correct the price", 10m, 2m));
        var original = (await discount.ReadAsync<CreditPostingReceipt>()).CreditNote;
        using var goods = await client.PostWithKeyAsync(path + "/returns",
            new CustomerReturnInput(No("CN-"), Today, "Return one unit", [new(sale.LineId, sale.LocationId, 1m)]));
        var physical = await goods.ReadAsync<CreditPostingReceipt>();
        Assert.Equal((100m, 20m), (physical.CreditNote.SubtotalAmount, physical.CreditNote.TaxAmount));
        using var reverse = await client.PostWithKeyAsync(path + $"/credit-notes/{original.CreditNoteId}/reversal",
            new ReverseCreditNoteInput(No("CN-R-"), "Undo unrelated discount"));
        var receipt = await reverse.ReadAsync<CreditPostingReceipt>();
        Assert.Equal((original.CreditNoteId, 120m, 120m),
            (receipt.CreditNote.ReversesCreditNoteId!.Value, receipt.CreditedAmount, receipt.BalanceDue));
        var returned = Assert.Single(physical.CreditNote.Returns);
        Assert.Equal(1L, await api.QueryAsync<long>(
            "SELECT count(*) FROM sales.sales_return WHERE credit_note_id=$1 AND movement_id=$2 AND quantity=1",
            physical.CreditNote.CreditNoteId, returned.MovementId));
        Assert.Equal((0m, 120m, 0m, 2m, 2m, 1m, 3L, 1L, 0L), await StateAsync(sale, invoice));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-15"), Trait("Rule", "SAL-17"), Trait("Rule", "SAL-18")]
    public async Task Concurrent_discount_reversals_cannot_together_undercredit_the_return()
    {
        var sale = await CreateSaleAsync(3m);
        var invoice = await BillAsync(sale, 3m);
        var path = InvoicePath(sale, invoice);
        var notes = new List<int>();
        for (var i = 0; i < 2; i++)
        {
            using var discount = await client.PostWithKeyAsync(path + "/credit-notes",
                new CreditNoteInput(No("CN-"), Today, "Correct the price", 75m, 15m));
            notes.Add((await discount.ReadAsync<CreditPostingReceipt>()).CreditNote.CreditNoteId);
        }
        using var goods = await client.PostWithKeyAsync(path + "/returns",
            new CustomerReturnInput(No("CN-"), Today, "Return two units", [new(sale.LineId, sale.LocationId, 2m)]));
        var physical = await goods.ReadAsync<CreditPostingReceipt>();
        Assert.Equal((150m, 30m, 360m), (physical.CreditNote.SubtotalAmount, physical.CreditNote.TaxAmount, physical.CreditedAmount));

        var responses = await Http.ParallelAsync(2, i => client.PostWithKeyAsync(path + $"/credit-notes/{notes[i - 1]}/reversal",
            new ReverseCreditNoteInput(No("CN-R-"), "Undo a price correction")));
        try
        {
            var posted = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
            var receipt = await posted.ReadAsync<CreditPostingReceipt>();
            Assert.Equal((270m, 90m), (receipt.CreditedAmount, receipt.BalanceDue)); // owes at most the kept unit
            await Assert.Single(responses, response => response != posted)
                .AssertProblemAsync(HttpStatusCode.Conflict, "sales_credit_reversal_leaves_return_short");
        }
        finally
        {
            foreach (var response in responses)
                response.Dispose();
        }
        Assert.Equal((0m, 270m, 0m, 3m, 3m, 2m, 4L, 1L, 0L), await StateAsync(sale, invoice));
        await api.AssertConsistentAsync();
    }

    private async Task<Sale> CreateSaleAsync(decimal quantity = 3m, decimal unitPrice = 100m, bool useWeight = false)
    {
        var customer = await api.QueryAsync<int>("SELECT customer_id FROM core.customer WHERE is_active ORDER BY customer_id LIMIT 1");
        using var orderResponse = await client.PostAsJsonAsync(Orders, new NewOrder(No("SO-"), customer, Today, "TRY"), Ct);
        var order = await orderResponse.ReadAsync<OrderHeader>();
        var item = useWeight
            ? await api.QueryAsync<int>("""
                INSERT INTO core.item (item_code, item_name, category_code, unit_code, is_sellable, list_price)
                VALUES ($1,'Weight credit test','CONSUMABLE','KG',true,0.15) RETURNING item_id
                """, No("KG-")[..12])
            : await api.QueryAsync<int>(
                "SELECT item_id FROM core.item WHERE is_active AND is_sellable AND NOT is_serialized AND unit_code='PIECE' ORDER BY item_id LIMIT 1");
        using var added = await client.PostAsJsonAsync($"{Orders}/{order.OrderId}/lines", new OrderLineInput(item, quantity, unitPrice, 20m), Ct);
        var line = await added.ReadAsync<OrderLineView>();
        using var confirmed = await client.PostWithKeyAsync($"{Orders}/{order.OrderId}/confirmation", new { });
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        var location = await api.QueryAsync<int>("""
            INSERT INTO inventory.stock_location(location_code, location_name, location_type)
            VALUES ($1,'Sales adjustment test','STORE') RETURNING location_id
            """, No("L")[..10]);
        await api.ExecuteAsync("""
            INSERT INTO inventory.stock_movement(movement_type, location_id, item_id, quantity, moved_on, recorded_by, reason)
            VALUES ('ADJUSTMENT_IN',$1,$2,10,$3,2,'Sales adjustment opening stock')
            """, location, item, Today);
        var document = await ShipmentApi.ShipAsync(client, order.OrderId, line.OrderLineId, location, quantity, Today);
        var shipmentId = Assert.IsType<int>(document.ShipmentId);
        var movementId = await api.QueryAsync<int>(
            "SELECT movement_id FROM sales.shipment WHERE shipment_id=$1 AND order_line_id=$2", shipmentId, line.OrderLineId);
        return new(order.OrderId, line.OrderLineId, item, location, shipmentId, movementId);
    }

    private async Task<(decimal Paid, decimal Credited, decimal Refunded, decimal Shipped, decimal Invoiced, decimal Returned,
        long Notes, long Returns, long Refunds)> StateAsync(Sale sale, InvoiceView invoice) =>
        (await api.QueryAsync<decimal>("SELECT paid_amount FROM sales.customer_invoice WHERE invoice_id=$1", invoice.InvoiceId),
         await api.QueryAsync<decimal>("SELECT credited_amount FROM sales.customer_invoice WHERE invoice_id=$1", invoice.InvoiceId),
         await api.QueryAsync<decimal>("SELECT refunded_amount FROM sales.customer_invoice WHERE invoice_id=$1", invoice.InvoiceId),
         await api.QueryAsync<decimal>("SELECT shipped_quantity FROM sales.sales_order_line WHERE order_line_id=$1", sale.LineId),
         await api.QueryAsync<decimal>("SELECT invoiced_quantity FROM sales.sales_order_line WHERE order_line_id=$1", sale.LineId),
         await api.QueryAsync<decimal>("SELECT returned_quantity FROM sales.sales_order_line WHERE order_line_id=$1", sale.LineId),
         await api.QueryAsync<long>("SELECT count(*) FROM sales.credit_note WHERE invoice_id=$1", invoice.InvoiceId),
         await api.QueryAsync<long>("SELECT count(*) FROM sales.sales_return WHERE order_line_id=$1", sale.LineId),
         await api.QueryAsync<long>("SELECT count(*) FROM sales.customer_payment WHERE invoice_id=$1 AND payment_type='REFUND'", invoice.InvoiceId));

    private sealed record Sale(int OrderId, int LineId, int ItemId, int LocationId, int ShipmentId, int MovementId);
}
