using System.Globalization;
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
