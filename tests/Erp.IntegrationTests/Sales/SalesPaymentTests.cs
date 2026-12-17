using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.IntegrationTests.Infrastructure;
using Erp.Sales.Features.Invoices;
using Erp.Sales.Features.Orders;
using Erp.Sales.Features.Payments;
using Erp.Shared.Commands;
using Erp.Shared.Queries;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Sales;

public sealed class SalesPaymentTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const string Orders = "/api/sales-orders";
    private readonly HttpClient client = api.LoginAs(ErpRoles.Sales);
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact, Trait("Rule", "SAL-12"), Trait("Rule", "SAL-13")]
    public async Task Partial_and_final_payments_update_the_balance_and_reject_a_cent_too_much()
    {
        var invoice = await CreateInvoiceAsync();
        using var part = await RecordAsync(invoice, Input(40m));
        Assert.Equal(HttpStatusCode.Created, part.StatusCode);
        var receipt = await part.ReadAsync<PaymentReceipt>();
        Assert.Equal(120m, receipt.InvoiceTotal);
        Assert.Equal(40m, receipt.PaidAmount);
        Assert.Equal(80m, receipt.BalanceDue);
        Assert.Equal("TRY", receipt.Payment.CurrencyCode);
        Assert.Null(receipt.Payment.ReversesPaymentId);
        using var read = await client.GetAsync(part.Headers.Location, Ct);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var detail = await read.ReadAsync<PaymentView>();
        Assert.Null(detail.ReversesPaymentId);
        Assert.Equal(receipt.Payment, detail);

        using var over = await RecordAsync(invoice, Input(80.01m));
        await over.AssertProblemAsync(HttpStatusCode.Conflict, "sales_payment_over_balance");
        await AssertStateAsync(invoice, 1, 40m, 80m);

        using var rest = await RecordAsync(invoice, Input(80m));
        var settled = await rest.ReadAsync<PaymentReceipt>();
        Assert.Equal(120m, settled.PaidAmount);
        Assert.Equal(0m, settled.BalanceDue);
        await AssertStateAsync(invoice, 2, 120m, 0m);
    }

    [Fact]
    public async Task Invoice_read_shows_current_balance_before_and_after_both_payments()
    {
        var invoice = await CreateInvoiceAsync();
        var route = $"{Orders}/{invoice.OrderId}/invoices/{invoice.InvoiceId}";
        async Task<InvoiceView> ReloadAsync()
        {
            using var read = await client.GetAsync(route, Ct);
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            return await read.ReadAsync<InvoiceView>();
        }
        var first = await ReloadAsync();
        Assert.Equal((120m, 0m, 120m), (first.TotalAmount, first.PaidAmount, first.BalanceDue));
        using var payment = await RecordAsync(invoice, Input(40.50m));
        Assert.Equal(HttpStatusCode.Created, payment.StatusCode);
        var partial = await ReloadAsync();
        Assert.Equal((120m, 40.50m, 79.50m), (partial.TotalAmount, partial.PaidAmount, partial.BalanceDue));
        using var overpayment = await RecordAsync(invoice, Input(79.51m));
        await overpayment.AssertProblemAsync(HttpStatusCode.Conflict, "sales_payment_over_balance");
        await AssertStateAsync(invoice, 1, 40.50m, 79.50m);
        using var finalPayment = await RecordAsync(invoice, Input(79.50m));
        Assert.Equal(HttpStatusCode.Created, finalPayment.StatusCode);
        var final = await ReloadAsync();
        Assert.Equal((120m, 120m, 0m), (final.TotalAmount, final.PaidAmount, final.BalanceDue));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Invoice_and_payment_history_reload_persisted_balances_and_page_payments()
    {
        var invoice = await CreateInvoiceAsync();
        var invoices = $"{Orders}/{invoice.OrderId}/invoices";
        var payments = Path(invoice);
        using var empty = await client.GetAsync(payments, Ct);
        var emptyHistory = await empty.ReadAsync<Paged<PaymentHistoryItem>>();
        Assert.Empty(emptyHistory.Items);
        Assert.Equal(0, emptyHistory.Total);

        using var first = await RecordAsync(invoice, Input(40.50m));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var firstReceipt = await first.ReadAsync<PaymentReceipt>();
        using var history = await client.GetAsync(invoices, Ct);
        var invoiceHistory = await history.ReadAsync<Paged<InvoiceHistoryItem>>();
        var invoiceItem = Assert.Single(invoiceHistory.Items);
        Assert.Equal(invoice.InvoiceId, invoiceItem.InvoiceId);
        Assert.Equal((120m, 40.50m, 79.50m), (invoiceItem.TotalAmount, invoiceItem.PaidAmount, invoiceItem.BalanceDue));
        Assert.Equal(1, invoiceHistory.Total);

        using var second = await RecordAsync(invoice, Input(79.50m));
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        var secondReceipt = await second.ReadAsync<PaymentReceipt>();
        using var page1 = await client.GetAsync($"{payments}?pageSize=1", Ct);
        var recent = await page1.ReadAsync<Paged<PaymentHistoryItem>>();
        var recentItem = Assert.Single(recent.Items);
        Assert.Equal(secondReceipt.Payment.PaymentId, recentItem.PaymentId);
        Assert.Equal(secondReceipt.Payment.PaymentNo, recentItem.PaymentNo);
        Assert.Equal("PAYMENT", recentItem.PaymentType);
        Assert.Equal(79.50m, recentItem.Amount);
        Assert.Equal((1, 1, 2), (recent.Page, recent.PageSize, recent.Total));
        using var page2 = await client.GetAsync($"{payments}?pageSize=1&page=2", Ct);
        var older = await page2.ReadAsync<Paged<PaymentHistoryItem>>();
        Assert.Equal(firstReceipt.Payment.PaymentId, Assert.Single(older.Items).PaymentId);
        Assert.Equal((2, 1, 2), (older.Page, older.PageSize, older.Total));

        using var wrongOrder = await client.GetAsync($"{Orders}/{int.MaxValue}/invoices/{invoice.InvoiceId}/payments", Ct);
        await wrongOrder.AssertProblemAsync(HttpStatusCode.NotFound, "sales_invoice_not_found");
        using var missingOrder = await client.GetAsync($"{Orders}/{int.MaxValue}/invoices", Ct);
        await missingOrder.AssertProblemAsync(HttpStatusCode.NotFound, "sales_order_not_found");
        using var invalidPage = await client.GetAsync($"{invoices}?pageSize=201", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalidPage.StatusCode);
        using var invalidPageNumber = await client.GetAsync($"{payments}?page=0", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalidPageNumber.StatusCode);
        await api.AssertConsistentAsync();
    }

    [Theory]
    [InlineData("en-US", "Issued", "Payment")]
    [InlineData("tr-TR", "Düzenlendi", "Tahsilat")]
    public async Task Invoice_and_payment_lists_include_localized_labels_beside_unchanged_codes(
        string language, string invoiceLabel, string paymentLabel)
    {
        var invoice = await CreateInvoiceAsync();
        using var recorded = await RecordAsync(invoice, Input(40m));
        Assert.Equal(HttpStatusCode.Created, recorded.StatusCode);

        async Task<JsonElement> ReadOnlyListItemAsync(string path)
        {
            using var reader = api.LoginAs(ErpRoles.Production);
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add("Accept-Language", language);
            using var response = await reader.SendAsync(request, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var page = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: Ct);
            return Assert.Single(page.GetProperty("items").EnumerateArray());
        }

        var invoiceRow = await ReadOnlyListItemAsync($"{Orders}/{invoice.OrderId}/invoices");
        Assert.Equal(invoice.InvoiceId, invoiceRow.GetProperty("invoiceId").GetInt32());
        Assert.Equal("ISSUED", invoiceRow.GetProperty("status").GetString());
        Assert.Equal(invoiceLabel, invoiceRow.GetProperty("statusLabel").GetString());
        Assert.Equal(80m, invoiceRow.GetProperty("balanceDue").GetDecimal());

        var paymentRow = await ReadOnlyListItemAsync(Path(invoice));
        Assert.Equal("PAYMENT", paymentRow.GetProperty("paymentType").GetString());
        Assert.Equal(paymentLabel, paymentRow.GetProperty("paymentTypeLabel").GetString());
        Assert.Equal(40m, paymentRow.GetProperty("amount").GetDecimal());
    }

    [Fact, Trait("Rule", "SAL-12"), Trait("Rule", "CORE-7")]
    public async Task Invalid_dates_amounts_and_wrong_invoice_leave_no_payment()
    {
        var invoice = await CreateInvoiceAsync();
        var input = Input(20m);
        using var before = await RecordAsync(invoice, input with { PaidOn = Today.AddDays(-1) });
        await before.AssertProblemAsync(HttpStatusCode.BadRequest, "sales_payment_date");
        using var future = await RecordAsync(invoice, input with { PaidOn = Today.AddDays(1) });
        await future.AssertProblemAsync(HttpStatusCode.BadRequest, "posting_date_in_future");
        using var fractionalCent = await RecordAsync(invoice, input with { Amount = 1.001m });
        await fractionalCent.AssertProblemAsync(HttpStatusCode.BadRequest, "sales_payment_invalid");
        using var zero = await RecordAsync(invoice, input with { Amount = 0m });
        Assert.Equal(HttpStatusCode.BadRequest, zero.StatusCode);
        using var wrongOrder = await RecordAsync(invoice with { OrderId = int.MaxValue }, input);
        await wrongOrder.AssertProblemAsync(HttpStatusCode.NotFound, "sales_invoice_not_found");
        await AssertStateAsync(invoice, 0, 0m, 120m);
    }

    [Fact, Trait("Rule", "SAL-12")]
    public async Task Unauthorized_missing_key_and_inactive_employee_cannot_record_payment()
    {
        var invoice = await CreateInvoiceAsync();
        var input = Input(20m);
        using var missing = await client.PostAsJsonAsync(Path(invoice), input, Ct);
        await missing.AssertProblemAsync(HttpStatusCode.BadRequest, "idempotency_key_required");
        using var wrongRole = await api.LoginAs(ErpRoles.Purchasing).PostWithKeyAsync(Path(invoice), input);
        Assert.Equal(HttpStatusCode.Forbidden, wrongRole.StatusCode);
        // A distinct Sales account proves the old token cannot post after deactivation.
        var employeeId = await api.CreateEmployeeAsync();
        var (_, employee) = await api.CreateUserAsync(employeeId, ErpRoles.Sales);
        using (employee)
        {
            using var signedIn = await employee.GetAsync("/api/auth/me", Ct);
            Assert.Equal(HttpStatusCode.OK, signedIn.StatusCode);
            await api.ExecuteAsync("""
                WITH inactive AS (
                    UPDATE core.employee SET is_active=false WHERE employee_id=$1 RETURNING employee_id
                )
                UPDATE hr.employment SET status='SUSPENDED'
                WHERE employee_id IN (SELECT employee_id FROM inactive)
                """, employeeId);
            using var inactive = await employee.PostWithKeyAsync(Path(invoice), input);
            await inactive.AssertProblemAsync(HttpStatusCode.Forbidden, "employee_not_active");
        }
        await AssertStateAsync(invoice, 0, 0m, 120m);
    }

    [Fact, Trait("Rule", "SAL-13")]
    public async Task Same_key_replays_the_original_receipt_and_duplicate_number_rolls_back()
    {
        var invoice = await CreateInvoiceAsync();
        var input = Input(20m);
        var key = Guid.NewGuid();
        var results = await Http.ParallelAsync(4, _ => RecordAsync(invoice, input, key));
        PaymentReceipt? original = null;
        var replays = 0;
        foreach (var response in results)
        {
            using (response)
            {
                Assert.Equal(HttpStatusCode.Created, response.StatusCode);
                var receipt = await response.ReadAsync<PaymentReceipt>();
                original ??= receipt;
                Assert.Equal(original, receipt);
                if (response.Headers.Contains(IdempotencyKey.ReplayedHeaderName))
                    replays++;
            }
        }
        Assert.Equal(3, replays);
        var duplicateKey = Guid.NewGuid();
        using var duplicate = await RecordAsync(invoice, input, duplicateKey);
        await duplicate.AssertProblemAsync(HttpStatusCode.Conflict, "sales_payment_no_taken");
        Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM api.idempotency_key WHERE key=$1", duplicateKey));
        await AssertStateAsync(invoice, 1, 20m, 100m);
        using var later = await RecordAsync(invoice, Input(15m));
        Assert.Equal(85m, (await later.ReadAsync<PaymentReceipt>()).BalanceDue);
        using var replay = await RecordAsync(invoice, input, key);
        Assert.Equal(original, await replay.ReadAsync<PaymentReceipt>());
        await AssertStateAsync(invoice, 2, 35m, 85m);
    }

    [Fact, Trait("Rule", "SAL-13")]
    public async Task Distinct_keys_cannot_overpay_in_parallel()
    {
        var invoice = await CreateInvoiceAsync();
        var results = await Http.ParallelAsync(20, _ => RecordAsync(invoice, Input(30m)));
        Assert.Equal(4, results.Count(response => response.StatusCode == HttpStatusCode.Created));
        foreach (var response in results)
        {
            using (response)
                if (response.StatusCode != HttpStatusCode.Created)
                    await response.AssertProblemAsync(HttpStatusCode.Conflict, "sales_payment_over_balance");
        }
        await AssertStateAsync(invoice, 4, 120m, 0m);
    }

    [Fact, Trait("Rule", "SAL-19")]
    public async Task Existing_credit_is_subtracted_before_accepting_new_money()
    {
        var invoice = await CreateInvoiceAsync();
        // Credit issuance is outside this slice; stage a consistent existing credit
        // so the receipt and the overpayment check use the actual balance.
        await api.ExecuteAsync("""
            WITH credit AS (
                INSERT INTO sales.credit_note (credit_note_no,invoice_id,order_id,issued_on,reason,subtotal_amount,tax_amount,issued_by)
                SELECT $1,invoice_id,order_id,issued_on,'Existing discount',25,5,issued_by
                FROM sales.customer_invoice WHERE invoice_id=$2
                RETURNING invoice_id
            )
            UPDATE sales.customer_invoice SET credited_amount=30
            WHERE invoice_id IN (SELECT invoice_id FROM credit)
            """, No("C-", 24), invoice.InvoiceId);
        using var over = await RecordAsync(invoice, Input(90.01m));
        await over.AssertProblemAsync(HttpStatusCode.Conflict, "sales_payment_over_balance");
        using var settled = await RecordAsync(invoice, Input(90m));
        Assert.Equal(0m, (await settled.ReadAsync<PaymentReceipt>()).BalanceDue);
        await AssertStateAsync(invoice, 1, 90m, 0m);
    }

    [Fact, Trait("Rule", "SAL-14")]
    public async Task Reversal_appends_one_row_and_reopens_balance()
    {
        var invoice = await CreateInvoiceAsync();
        using var payment = await RecordAsync(invoice, Input(40m));
        var original = await payment.ReadAsync<PaymentReceipt>();
        var path = $"{Path(invoice)}/{original.Payment.PaymentId}/reverse";
        var key = Guid.NewGuid();
        var input = new PaymentReversalInput(No("REV-", 32), Today);
        using var response = await client.PostWithKeyAsync(path, input, key);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var reversed = await response.ReadAsync<PaymentReceipt>();
        Assert.Equal(0m, reversed.PaidAmount);
        Assert.Equal(120m, reversed.BalanceDue);
        Assert.Equal(original.Payment.PaymentId, reversed.Payment.ReversesPaymentId);
        using var detail = await client.GetAsync(response.Headers.Location, Ct);
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        var read = await detail.ReadAsync<PaymentView>();
        Assert.Equal(original.Payment.PaymentId, read.ReversesPaymentId);
        Assert.Equal(reversed.Payment, read);
        using var replay = await client.PostWithKeyAsync(path, input, key);
        Assert.Equal(reversed, await replay.ReadAsync<PaymentReceipt>());
        using var repeat = await client.PostWithKeyAsync(path, input with { PaymentNo = No("REV-", 32) });
        await repeat.AssertProblemAsync(HttpStatusCode.Conflict, "sales_payment_reversal_unavailable");
        Assert.Equal(original.Payment.PaymentId, await api.QueryAsync<int>(
            "SELECT reverses_payment_id FROM sales.customer_payment WHERE payment_id=$1", reversed.Payment.PaymentId));
        await AssertStateAsync(invoice, 2, 0m, 120m); // Includes the database consistency check.
    }

    [Fact, Trait("Rule", "SAL-14")]
    public async Task Distinct_keys_can_reverse_the_same_payment_only_once_in_parallel()
    {
        var invoice = await CreateInvoiceAsync();
        using var payment = await RecordAsync(invoice, Input(40m));
        Assert.Equal(HttpStatusCode.Created, payment.StatusCode);
        var original = await payment.ReadAsync<PaymentReceipt>();
        using var other = await RecordAsync(invoice, Input(15m));
        Assert.Equal(HttpStatusCode.Created, other.StatusCode);
        await AssertStateAsync(invoice, 2, 55m, 65m);

        var path = $"{Path(invoice)}/{original.Payment.PaymentId}/reverse";
        var results = await Http.ParallelAsync(20, _ => client.PostWithKeyAsync(path,
            new PaymentReversalInput(No("REV-", 32), Today), Guid.NewGuid()));
        try
        {
            var success = Assert.Single(results, response => response.StatusCode == HttpStatusCode.Created);
            var reversal = await success.ReadAsync<PaymentReceipt>();
            Assert.Equal(original.Payment.PaymentId, reversal.Payment.ReversesPaymentId);
            Assert.Equal((15m, 105m), (reversal.PaidAmount, reversal.BalanceDue));
            var rejected = results.Where(response => response != success).ToArray();
            Assert.Equal(19, rejected.Length);
            foreach (var response in rejected)
                await response.AssertProblemAsync(HttpStatusCode.Conflict, "sales_payment_reversal_unavailable");

            Assert.Equal(reversal.Payment.PaymentId, await api.QueryAsync<int>(
                "SELECT payment_id FROM sales.customer_payment WHERE reverses_payment_id=$1", original.Payment.PaymentId));
            await AssertStateAsync(invoice, 3, 15m, 105m);
        }
        finally
        {
            foreach (var response in results)
                response.Dispose();
        }
    }

    private async Task AssertStateAsync(InvoiceView invoice, long count, decimal paid, decimal balance)
    {
        Assert.Equal(count, await api.QueryAsync<long>("SELECT count(*) FROM sales.customer_payment WHERE invoice_id=$1", invoice.InvoiceId));
        Assert.Equal(paid, await api.QueryAsync<decimal>("SELECT paid_amount FROM sales.customer_invoice WHERE invoice_id=$1", invoice.InvoiceId));
        Assert.Equal(balance, await api.QueryAsync<decimal>(
            "SELECT total_amount - credited_amount - paid_amount + refunded_amount FROM sales.customer_invoice WHERE invoice_id=$1", invoice.InvoiceId));
        await api.AssertConsistentAsync();
    }

    private async Task<InvoiceView> CreateInvoiceAsync()
    {
        var customer = await api.QueryAsync<int>("SELECT customer_id FROM core.customer WHERE is_active ORDER BY customer_id LIMIT 1");
        using var created = await client.PostAsJsonAsync(Orders, new NewOrder(No("P-O-", 24), customer, Today, "TRY"), Ct);
        var order = await created.ReadAsync<OrderHeader>();
        var item = await api.QueryAsync<int>(
            "SELECT item_id FROM core.item WHERE is_active AND is_sellable AND NOT is_serialized AND unit_code='PIECE' ORDER BY item_id LIMIT 1");
        using var added = await client.PostAsJsonAsync($"{Orders}/{order.OrderId}/lines", new OrderLineInput(item, 1m, 100m, 20m), Ct);
        var line = await added.ReadAsync<OrderLineView>();
        using var confirmed = await client.PostWithKeyAsync($"{Orders}/{order.OrderId}/confirmation", new { });
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        var location = await api.QueryAsync<int>("""
            INSERT INTO inventory.stock_location(location_code, location_name, location_type)
            VALUES ($1,'Payment test','STORE') RETURNING location_id
            """, No("P", 10));
        await api.ExecuteAsync("""
            INSERT INTO inventory.stock_movement (movement_type, location_id, item_id, quantity, moved_on, recorded_by, reason)
            VALUES ('ADJUSTMENT_IN',$1,$2,1,$3,2,'Payment test opening stock')
            """, location, item, Today);
        using var shipped = await client.PostWithKeyAsync($"{Orders}/{order.OrderId}/shipments",
            new ShipmentInput(line.OrderLineId, location, 1m, Today));
        _ = await shipped.ReadAsync<ShipmentView>();
        using var issued = await client.PostWithKeyAsync($"{Orders}/{order.OrderId}/invoices",
            new InvoiceInput(No("P-I-", 24), Today, Today.AddDays(5), [new(line.OrderLineId, 1m)]));
        return await issued.ReadAsync<InvoiceView>();
    }

    private Task<HttpResponseMessage> RecordAsync(InvoiceView invoice, PaymentInput input, Guid? key = null) =>
        client.PostWithKeyAsync(Path(invoice), input, key);
    private static string Path(InvoiceView invoice) => $"{Orders}/{invoice.OrderId}/invoices/{invoice.InvoiceId}/payments";
    private static PaymentInput Input(decimal amount) => new(No("PAY-", 32), Today, amount);
    private static string No(string prefix, int length) => (prefix + Guid.NewGuid().ToString("N"))[..length];
}
