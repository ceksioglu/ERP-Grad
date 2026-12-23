using System.Globalization;
using System.Net.Http.Json;
using Erp.IntegrationTests.Infrastructure;
using Erp.Purchasing.Features.Invoices;
using Erp.Purchasing.Features.Orders;
using Erp.Purchasing.Features.Payments;
using Npgsql;
using static Erp.IntegrationTests.Purchasing.PurchasingData;

namespace Erp.IntegrationTests.Purchasing;

/// <summary>
/// database/reports/p2p/weekly_purchasing.sql agrees with what the API says about the same orders,
/// so the report can be shown next to the API without the two telling different stories.
/// </summary>
public sealed class WeeklyReportTests(ErpApi api) : IClassFixture<ErpApi>
{
    private readonly PurchasingData data = new(api);

    private sealed record Row(
        string OrderStatus, decimal OrderedQty, decimal AcceptedQty, decimal RejectedQty, decimal AcceptedThisWeek, decimal OrderedNet,
        long Invoices, string ThreeWayMatch, long AwaitingApproval, decimal InvoicedTotal, decimal PaidThisWeek, decimal BalanceDue);

    [Fact]
    public async Task The_weekly_report_shows_each_order_as_the_api_does()
    {
        // Received 8 of 10 (2 rejected), invoiced, approved and paid in full.
        var paidOrder = await data.ApprovedOrderAsync(quantity: 10);
        var location = await data.NewLocationAsync();
        var paidReceipt = await (await data.ReceiveAsync(paidOrder.OrderId, location, paidOrder.Lines[0].OrderLineId, 8, 2, "Broken edge"))
            .ReadAsync<Erp.Purchasing.Features.Receipts.ReceiptDetails>();
        var paidInvoice = await data.ApprovedInvoiceAsync(paidReceipt);
        await (await data.PayAsync(paidInvoice.InvoiceId, paidInvoice.TotalAmount)).ReadAsync<PaymentDetails>();

        // Invoiced 50 above the order price: the match fails and the invoice waits for approval.
        var (varianceOrder, varianceReceipt, _) = await data.ReceivedOrderAsync(quantity: 2);
        var varianceInvoice = await (await data.RecordInvoiceAsync(varianceOrder.OrderId,
            [new { receiptLineId = varianceReceipt.Lines[0].ReceiptLineId, quantity = 2m, unitPrice = BoardPrice + 50, taxRate = 20 }]))
            .ReadAsync<InvoiceDetails>();
        var varianceMatch = await (await data.Purchasing.GetAsync($"/api/supplier-invoices/{varianceInvoice.InvoiceId}/three-way-match", Cancel))
            .ReadAsync<ThreeWayMatch>();

        // Paid, then the payment was reversed: no money moved this week and the whole invoice is still due.
        var (reversedOrder, reversedReceipt, _) = await data.ReceivedOrderAsync(quantity: 1);
        var reversedInvoice = await data.ApprovedInvoiceAsync(reversedReceipt);
        var payment = await (await data.PayAsync(reversedInvoice.InvoiceId, reversedInvoice.TotalAmount)).ReadAsync<PaymentDetails>();
        await (await data.Purchasing.PostWithKeyAsync($"/api/supplier-payments/{payment.PaymentId}/reverse", new { })).ReadAsync<PaymentDetails>();

        // Approved and waiting for the goods; a draft stays out of the report.
        var openOrder = await data.ApprovedOrderAsync(quantity: 3);
        var draft = await (await data.CreateOrderAsync(BoardSupplier, Board, 1)).ReadAsync<OrderDetails>();

        var report = await RunReportAsync(Monday(Today));
        var paidInvoiceNow = await GetInvoiceAsync(paidInvoice.InvoiceId);
        var reversedInvoiceNow = await GetInvoiceAsync(reversedInvoice.InvoiceId);

        Assert.Equal(new Row("APPROVED", 10, 8, 2, 8, paidOrder.NetAmount, 1, "MATCHED", 0, paidInvoice.TotalAmount, paidInvoice.TotalAmount,
            paidInvoiceNow.BalanceDue), report[paidOrder.OrderNo]);
        Assert.Equal("VARIANCE", report[varianceOrder.OrderNo].ThreeWayMatch);
        Assert.False(varianceMatch.Matched);
        Assert.Equal((1L, varianceInvoice.TotalAmount, varianceInvoice.BalanceDue), (report[varianceOrder.OrderNo].AwaitingApproval,
            report[varianceOrder.OrderNo].InvoicedTotal, report[varianceOrder.OrderNo].BalanceDue));
        Assert.Equal((0m, reversedInvoiceNow.BalanceDue), (report[reversedOrder.OrderNo].PaidThisWeek, report[reversedOrder.OrderNo].BalanceDue));
        Assert.Equal(reversedInvoice.TotalAmount, reversedInvoiceNow.BalanceDue);
        Assert.Equal(("NOT INVOICED", 0m, 3m), (report[openOrder.OrderNo].ThreeWayMatch, report[openOrder.OrderNo].AcceptedQty,
            report[openOrder.OrderNo].OrderedQty));
        Assert.False(report.ContainsKey(draft.OrderNo));
        Assert.Equal(0m, paidInvoiceNow.BalanceDue);
    }

    [Theory]
    [InlineData(1, "MATCHED")]
    [InlineData(1.01, "VARIANCE")]
    public async Task The_weekly_report_has_the_same_price_tolerance_as_the_api(decimal above, string expected)
    {
        var (order, receipt, _) = await data.ReceivedOrderAsync(quantity: 1);
        await (await data.RecordInvoiceAsync(order.OrderId,
            [new { receiptLineId = receipt.Lines[0].ReceiptLineId, quantity = 1m, unitPrice = BoardPrice + above, taxRate = 20 }])).ReadAsync<InvoiceDetails>();

        Assert.Equal(expected, (await RunReportAsync(Monday(Today)))[order.OrderNo].ThreeWayMatch);
    }

    [Theory]
    [InlineData(0, 998.99, "VARIANCE")]
    [InlineData(0, 999, "MATCHED")] // 1,000 too much, less the tolerance
    [InlineData(2, 798.99, "VARIANCE")] // two credited as returned, so 800 too much
    [InlineData(2, 799, "MATCHED")]
    public async Task The_weekly_report_counts_credit_notes_toward_prices_as_the_api_does(decimal returned, decimal credited, string expected)
    {
        var (order, receipt, _) = await data.ReceivedOrderAsync(quantity: 10);
        var line = receipt.Lines[0].ReceiptLineId;
        var invoice = await (await data.RecordInvoiceAsync(order.OrderId,
            [new { receiptLineId = line, quantity = 4m, unitPrice = BoardPrice + 100 }, new { receiptLineId = line, quantity = 6m, unitPrice = BoardPrice + 100 }]))
            .ReadAsync<InvoiceDetails>();
        var allowance = 1m; // each of the two lines may be 1.00 off, and the credit has to cover the rest
        if (returned > 0)
        {
            var back = await (await data.Purchasing.PostWithKeyAsync($"/api/goods-receipts/{receipt.ReceiptId}/lines/{line}/returns",
                new { quantity = returned, reason = "Scratched", replacementExpected = false })).ReadAsync<Erp.Purchasing.Features.Returns.ReturnDetails>();
            await CreditAsync(returned * (BoardPrice + 100), back.ReturnId);
        }
        await CreditAsync(credited - allowance);

        var match = await (await data.Purchasing.GetAsync($"/api/supplier-invoices/{invoice.InvoiceId}/three-way-match", Cancel)).ReadAsync<ThreeWayMatch>();

        Assert.Equal(credited - allowance, match.PriceCreditedAmount);
        Assert.Equal(expected == "MATCHED", match.Matched);
        Assert.Equal(expected, (await RunReportAsync(Monday(Today)))[order.OrderNo].ThreeWayMatch);

        async Task CreditAsync(decimal net, params int[] returnIds) =>
            await (await data.Purchasing.PostWithKeyAsync($"/api/supplier-invoices/{invoice.InvoiceId}/credit-notes", new
            {
                creditNoteNo = $"CN-{Guid.NewGuid():N}"[..20],
                issuedOn = Today,
                reason = "Correction",
                subtotalAmount = net,
                taxAmount = decimal.Round(net * 0.2m, 2),
                returnIds,
            })).ReadAsync<CreditNoteDetails>();
    }

    [Theory]
    [InlineData(0, 0, false, "VARIANCE")] // the price corrected, but not its VAT
    [InlineData(0, 199.79, false, "VARIANCE")] // 199.80 is the VAT on what's above the tolerance
    [InlineData(0, 199.80, false, "MATCHED")]
    [InlineData(10, 200, false, "MATCHED")] // everything went back at the corrected price
    [InlineData(10, 200, true, "VARIANCE")] // the correction was reversed since
    [InlineData(4, 200, true, "VARIANCE")]
    public async Task The_weekly_report_counts_the_VAT_and_returned_goods_of_a_corrected_price_as_the_api_does(
        decimal returned, decimal tax, bool reversed, string expected)
    {
        var (order, receipt, _) = await data.ReceivedOrderAsync(quantity: 10);
        var line = receipt.Lines[0].ReceiptLineId;
        var invoice = await (await data.RecordInvoiceAsync(order.OrderId, [new { receiptLineId = line, quantity = 10m, unitPrice = BoardPrice + 100 }])).ReadAsync<InvoiceDetails>();
        var correction = await CreditAsync(1000, tax);
        if (returned > 0)
        {
            var back = await (await data.Purchasing.PostWithKeyAsync($"/api/goods-receipts/{receipt.ReceiptId}/lines/{line}/returns",
                new { quantity = returned, reason = "Scratched", replacementExpected = false })).ReadAsync<Erp.Purchasing.Features.Returns.ReturnDetails>();
            await CreditAsync(returned * BoardPrice, returned * BoardPrice * 0.2m, back.ReturnId);
        }
        if (reversed)
        {
            await (await data.Purchasing.PostWithKeyAsync($"/api/supplier-invoices/{invoice.InvoiceId}/credit-notes/{correction.CreditNoteId}/reverse", new { }))
                .ReadAsync<CreditNoteDetails>();
        }

        var match = await (await data.Purchasing.GetAsync($"/api/supplier-invoices/{invoice.InvoiceId}/three-way-match", Cancel)).ReadAsync<ThreeWayMatch>();

        Assert.Equal(expected == "MATCHED", match.Matched);
        Assert.Equal(expected, (await RunReportAsync(Monday(Today)))[order.OrderNo].ThreeWayMatch);

        async Task<CreditNoteDetails> CreditAsync(decimal net, decimal vat, params int[] returnIds) =>
            await (await data.Purchasing.PostWithKeyAsync($"/api/supplier-invoices/{invoice.InvoiceId}/credit-notes", new
            {
                creditNoteNo = $"CN-{Guid.NewGuid():N}"[..20],
                issuedOn = Today,
                reason = "Correction",
                subtotalAmount = net,
                taxAmount = vat,
                returnIds,
            })).ReadAsync<CreditNoteDetails>();
    }

    [Fact]
    public async Task A_return_counts_as_billed_in_the_weekly_report_only_until_it_is_credited_as_in_the_api()
    {
        var (order, receipt, _) = await data.ReceivedOrderAsync(quantity: 2);
        var invoice = await data.ApprovedInvoiceAsync(receipt);
        var line = receipt.Lines[0].ReceiptLineId;
        var returned = await (await data.Purchasing.PostWithKeyAsync($"/api/goods-receipts/{receipt.ReceiptId}/lines/{line}/returns",
            new { quantity = 1, reason = "Scratched", replacementExpected = false })).ReadAsync<Erp.Purchasing.Features.Returns.ReturnDetails>();
        var before = await MatchesAsync();
        await (await data.Purchasing.PostWithKeyAsync($"/api/supplier-invoices/{invoice.InvoiceId}/credit-notes", new
        {
            creditNoteNo = $"CN-{Guid.NewGuid():N}"[..20],
            issuedOn = Today,
            reason = "Returned goods",
            subtotalAmount = BoardPrice,
            taxAmount = BoardPrice * 0.2m,
            returnIds = new[] { returned.ReturnId },
        })).ReadAsync<CreditNoteDetails>();

        Assert.Equal((false, "VARIANCE"), before);
        Assert.Equal((true, "MATCHED"), await MatchesAsync());

        async Task<(bool Api, string Report)> MatchesAsync() => (
            (await (await data.Purchasing.GetAsync($"/api/supplier-invoices/{invoice.InvoiceId}/three-way-match", Cancel)).ReadAsync<ThreeWayMatch>()).Matched,
            (await RunReportAsync(Monday(Today)))[order.OrderNo].ThreeWayMatch);
    }

    [Fact]
    public async Task An_order_with_a_matched_invoice_and_one_without_lines_is_incomplete_not_matched()
    {
        var (order, receipt, _) = await data.ReceivedOrderAsync(quantity: 2);
        await data.ApprovedInvoiceAsync(receipt); // matched
        var empty = await (await data.RecordInvoiceAsync(order.OrderId)).ReadAsync<InvoiceDetails>(); // no lines yet
        var emptyMatch = await (await data.Purchasing.GetAsync($"/api/supplier-invoices/{empty.InvoiceId}/three-way-match", Cancel))
            .ReadAsync<ThreeWayMatch>();

        var report = await RunReportAsync(Monday(Today));

        Assert.False(emptyMatch.Matched);
        Assert.Equal(("INCOMPLETE", 2L), (report[order.OrderNo].ThreeWayMatch, report[order.OrderNo].Invoices));
    }

    [Fact]
    public async Task An_order_whose_only_activity_this_week_is_a_return_or_a_credit_note_is_listed()
    {
        // Ordered, received and invoiced three weeks ago; nothing else happened to either order since then.
        var thisWeek = Monday(Today);
        var earlier = thisWeek.AddDays(-21);
        var returned = await InvoicedEarlierAsync(earlier);
        var credited = await InvoicedEarlierAsync(earlier);

        // This week: one order only sends goods back, the other only gets a credit note.
        var receipt = returned.Receipt;
        await (await data.Purchasing.PostWithKeyAsync(
            $"/api/goods-receipts/{receipt.ReceiptId}/lines/{receipt.Lines[0].ReceiptLineId}/returns", new { quantity = 1, reason = "Scratched" }))
            .ReadAsync<Erp.Purchasing.Features.Returns.ReturnDetails>();
        await (await data.Purchasing.PostWithKeyAsync($"/api/supplier-invoices/{credited.Invoice.InvoiceId}/credit-notes",
            new { creditNoteNo = "CN-WEEK", issuedOn = Today, reason = "Price", subtotalAmount = 100, taxAmount = 20 })).ReadAsync<CreditNoteDetails>();

        var report = await RunReportAsync(thisWeek);
        var weekBefore = await RunReportAsync(thisWeek.AddDays(-7));

        Assert.True(report.ContainsKey(returned.Order.OrderNo), "an order whose only activity this week is a return is listed");
        Assert.True(report.ContainsKey(credited.Order.OrderNo), "an order whose only activity this week is a credit note is listed");
        Assert.Equal((0m, 0m), (report[returned.Order.OrderNo].AcceptedThisWeek, report[returned.Order.OrderNo].PaidThisWeek));
        Assert.Equal((await GetInvoiceAsync(credited.Invoice.InvoiceId)).BalanceDue, report[credited.Order.OrderNo].BalanceDue);
        Assert.False(weekBefore.ContainsKey(returned.Order.OrderNo));
        Assert.False(weekBefore.ContainsKey(credited.Order.OrderNo));
    }

    [Fact]
    public async Task A_week_without_activity_is_empty()
    {
        await data.ApprovedOrderAsync(quantity: 1);

        var report = await RunReportAsync(Monday(Today).AddDays(-7 * 52 * 5));

        Assert.Empty(report);
    }

    [Fact]
    public async Task A_week_start_that_is_not_a_Monday_is_refused()
    {
        var monday = Monday(Today);

        var tuesday = await Assert.ThrowsAsync<PostgresException>(() => RunReportAsync(monday.AddDays(1)));
        var sunday = await Assert.ThrowsAsync<PostgresException>(() => RunReportAsync(monday.AddDays(-1)));
        var report = await RunReportAsync(monday);

        Assert.Contains("week_start must be a Monday, not Tuesday", tuesday.MessageText);
        Assert.Contains("week_start must be a Monday, not Sunday", sunday.MessageText);
        Assert.NotNull(report);
    }

    /// <summary>An approved order of 3 boards, ordered, received and invoiced (approved) on <paramref name="day"/>.</summary>
    private async Task<(OrderDetails Order, Erp.Purchasing.Features.Receipts.ReceiptDetails Receipt, InvoiceDetails Invoice)> InvoicedEarlierAsync(DateOnly day)
    {
        var created = await (await data.Purchasing.PostAsJsonAsync("/api/purchase-orders", new
        {
            supplierId = BoardSupplier,
            expectedOn = day.AddDays(2),
            orderedOn = day,
            lines = new[] { new { itemId = Board, quantity = 3m } },
        }, Cancel)).ReadAsync<OrderDetails>();
        var order = await (await data.Purchasing.PostWithKeyAsync($"/api/purchase-orders/{created.OrderId}/approve", new { })).ReadAsync<OrderDetails>();
        var location = await data.NewLocationAsync();
        var receipt = await (await data.ReceiveAsync(order.OrderId, location, order.Lines[0].OrderLineId, 3, receivedOn: day))
            .ReadAsync<Erp.Purchasing.Features.Receipts.ReceiptDetails>();
        var recorded = await (await data.RecordInvoiceAsync(order.OrderId,
            [new { receiptLineId = receipt.Lines[0].ReceiptLineId, quantity = 3m }], issuedOn: day)).ReadAsync<InvoiceDetails>();
        var invoice = await (await data.Purchasing.PostWithKeyAsync($"/api/supplier-invoices/{recorded.InvoiceId}/approve", new { }))
            .ReadAsync<InvoiceDetails>();
        return (order, receipt, invoice);
    }

    private static DateOnly Monday(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    private async Task<InvoiceDetails> GetInvoiceAsync(int id) =>
        await (await data.Purchasing.GetAsync($"/api/supplier-invoices/{id}", Cancel)).ReadAsync<InvoiceDetails>();

    /// <summary>Runs the report file as psql would, with week_start set, and keys the rows by order number.</summary>
    private async Task<Dictionary<string, Row>> RunReportAsync(DateOnly weekStart)
    {
        var sql = await File.ReadAllTextAsync(Erp.Tests.Repository.PathTo("database", "reports", "p2p", "weekly_purchasing.sql"), Cancel);
        sql = sql.Replace(":'week_start'", $"'{weekStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}'", StringComparison.Ordinal);
        await using var connection = new NpgsqlConnection(api.ConnectionString);
        await connection.OpenAsync(Cancel);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(Cancel);
        var rows = new Dictionary<string, Row>();
        while (await reader.ReadAsync(Cancel))
        {
            rows.Add(reader.GetString(reader.GetOrdinal("order_no")), new Row(
                reader.GetString(reader.GetOrdinal("order_status")),
                reader.GetDecimal(reader.GetOrdinal("ordered_qty")),
                reader.GetDecimal(reader.GetOrdinal("accepted_qty")),
                reader.GetDecimal(reader.GetOrdinal("rejected_qty")),
                reader.GetDecimal(reader.GetOrdinal("accepted_this_week")),
                reader.GetDecimal(reader.GetOrdinal("ordered_net")),
                reader.GetInt64(reader.GetOrdinal("invoices")),
                reader.GetString(reader.GetOrdinal("three_way_match")),
                reader.GetInt64(reader.GetOrdinal("awaiting_approval")),
                reader.GetDecimal(reader.GetOrdinal("invoiced_total")),
                reader.GetDecimal(reader.GetOrdinal("paid_this_week")),
                reader.GetDecimal(reader.GetOrdinal("balance_due"))));
        }
        return rows;
    }
}
