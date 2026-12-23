using System.Globalization;
using Erp.Purchasing.Data;
using Erp.Purchasing.Errors;
using Erp.Purchasing.Features.Common;
using Erp.Shared.Commands;
using Erp.Shared.Errors;
using Erp.Shared.Rules;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Purchasing.Features.Invoices;

internal sealed class InvoiceHandlers(PurchasingDbContext db, ICurrentUser user, IPostingRules rules, InvoiceQueries queries)
    : ICommandHandler<RecordInvoice, InvoiceDetails>,
      ICommandHandler<AddInvoiceLines, InvoiceDetails>,
      ICommandHandler<ChangeInvoiceStatus, InvoiceDetails>
{
    internal const decimal DefaultTaxRate = 20;

    public async Task<InvoiceDetails> HandleAsync(RecordInvoice command, CancellationToken cancellationToken)
    {
        var request = command.Request;
        // FOR SHARE: the order can't be cancelled between this check and the commit.
        var order = await db.PurchaseOrders
            .FromSql($"SELECT * FROM purchasing.purchase_order WHERE order_id = {request.OrderId} FOR SHARE")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new ErpException(PurchasingErrors.OrderNotFound, request.OrderId!.Value);
        if (order.Status is "DRAFT" or "CANCELLED")
        {
            throw new ErpException(PurchasingErrors.InvoiceStatusInvalid, order.OrderNo, order.Status, "invoiced");
        }
        var issuedOn = request.IssuedOn!.Value;
        rules.EnsureNotInFuture(issuedOn); // CORE-7
        if (issuedOn < order.OrderedOn)
        {
            throw new ErpException(PurchasingErrors.InvoiceBeforeOrder, Day(issuedOn), order.OrderNo, Day(order.OrderedOn)); // PUR-9
        }
        var dueOn = request.DueOn ?? issuedOn.AddDays(order.PaymentTermsDays);
        if (dueOn < issuedOn)
        {
            throw new ErpException(PurchasingErrors.InvoiceDueBeforeIssue);
        }
        var invoiceNo = request.InvoiceNo!.Trim();
        // PUR-9: a cancelled invoice's number can be used again, to record the supplier's document as it is after a mistake.
        if (await db.SupplierInvoices.AnyAsync(
                i => i.SupplierId == order.SupplierId && i.InvoiceNo == invoiceNo && i.Status != "CANCELLED", cancellationToken))
        {
            throw new ErpException(PurchasingErrors.InvoiceNumberTaken); // supplier_invoice_number_used_once catches a race
        }
        var invoice = new SupplierInvoice
        {
            InvoiceNo = invoiceNo,
            OrderId = order.OrderId,
            SupplierId = order.SupplierId, // PUR-9: the invoice_matches_order foreign key holds these to the order's
            CurrencyCode = order.CurrencyCode,
            IssuedOn = issuedOn,
            DueOn = dueOn,
            Status = "RECEIVED",
            RecordedBy = user.EmployeeId,
        };
        db.SupplierInvoices.Add(invoice);
        await db.SaveChangesAsync(cancellationToken);
        if (request.Lines is { Count: > 0 } lines)
        {
            await AddLinesAsync(invoice, lines, cancellationToken);
        }
        return await queries.GetAsync(invoice.InvoiceId, cancellationToken);
    }

    public async Task<InvoiceDetails> HandleAsync(AddInvoiceLines command, CancellationToken cancellationToken)
    {
        var invoice = await LockAsync(command.InvoiceId, cancellationToken);
        if (invoice.Status is not ("RECEIVED" or "DISPUTED") || invoice.ApprovedBy is not null)
        {
            throw new ErpException(PurchasingErrors.InvoiceNotOpen, invoice.InvoiceNo, invoice.Status); // PUR-17
        }
        rules.EnsureNotInFuture(invoice.IssuedOn); // CORE-7: its lines are what it bills on that day
        await AddLinesAsync(invoice, command.Lines, cancellationToken);
        return await queries.GetAsync(invoice.InvoiceId, cancellationToken);
    }

    public async Task<InvoiceDetails> HandleAsync(ChangeInvoiceStatus command, CancellationToken cancellationToken)
    {
        var invoice = await LockAsync(command.InvoiceId, cancellationToken);
        switch (command.Action)
        {
            case InvoiceAction.Approve:
                Require(invoice, "approved", "RECEIVED");
                if (!await db.SupplierInvoiceLines.AnyAsync(l => l.InvoiceId == invoice.InvoiceId, cancellationToken))
                {
                    throw new ErpException(PurchasingErrors.InvoiceEmpty, invoice.InvoiceNo);
                }
                // PUR-12: compare the stored order, receipts and invoice. The order is held FOR SHARE first (a credit
                // note reversal can't change what it is billed for), then the receipt lines are locked, so a return
                // can't slip in between the match and the commit.
                await db.Database.ExecuteSqlAsync(
                    $"SELECT 1 FROM purchasing.purchase_order WHERE order_id = {invoice.OrderId} FOR SHARE", cancellationToken);
                await db.Database.ExecuteSqlAsync(
                    $"""
                    SELECT 1 FROM purchasing.goods_receipt_line
                    WHERE receipt_line_id IN (SELECT receipt_line_id FROM purchasing.supplier_invoice_line WHERE invoice_id = {invoice.InvoiceId})
                    ORDER BY receipt_line_id FOR NO KEY UPDATE
                    """, cancellationToken);
                var match = await queries.MatchAsync(invoice.InvoiceId, cancellationToken);
                if (!match.Matched)
                {
                    throw new ErpException(PurchasingErrors.ThreeWayMatchFailed, invoice.InvoiceNo, Describe(match));
                }
                invoice.Status = "APPROVED";
                invoice.ApprovedBy = user.EmployeeId;
                break;
            case InvoiceAction.Dispute:
                Require(invoice, "disputed", "RECEIVED", "APPROVED");
                invoice.Status = "DISPUTED";
                break;
            case InvoiceAction.Resolve:
                Require(invoice, "resolved", "DISPUTED");
                invoice.Status = invoice.ApprovedBy is null ? "RECEIVED" : "APPROVED";
                break;
            case InvoiceAction.Cancel:
                Require(invoice, "cancelled", "RECEIVED", "APPROVED", "DISPUTED");
                if (invoice.PaidAmount != 0 || invoice.CreditedAmount != 0 || invoice.RefundedAmount != 0)
                {
                    throw new ErpException(PurchasingErrors.InvoiceHasSettlements, invoice.InvoiceNo);
                }
                // CORE-7: cancelling takes what it billed out of its day. One without lines billed nothing, so it can
                // still go once that day is closed.
                if (await db.SupplierInvoiceLines.AnyAsync(l => l.InvoiceId == invoice.InvoiceId, cancellationToken))
                {
                    rules.EnsureNotInFuture(invoice.IssuedOn);
                }
                // A cancelled invoice bills nothing: its receipt lines can be billed again.
                await db.Database.ExecuteSqlAsync(
                    $"""
                    UPDATE purchasing.goods_receipt_line r SET billed_quantity = r.billed_quantity - b.quantity
                    FROM (SELECT receipt_line_id, sum(quantity) AS quantity FROM purchasing.supplier_invoice_line
                          WHERE invoice_id = {invoice.InvoiceId} GROUP BY receipt_line_id) b
                    WHERE r.receipt_line_id = b.receipt_line_id
                    """, cancellationToken);
                invoice.Status = "CANCELLED";
                break;
        }
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(invoice.InvoiceId, cancellationToken);
    }

    private async Task AddLinesAsync(SupplierInvoice invoice, IReadOnlyList<InvoiceLineRequest> lines, CancellationToken cancellationToken)
    {
        Money.EnsureCents([.. lines.SelectMany(line => new[] { line.UnitPrice, line.TaxRate }).OfType<decimal>()]);
        var last = await db.SupplierInvoiceLines.Where(l => l.InvoiceId == invoice.InvoiceId).MaxAsync(l => (int?)l.LineNo, cancellationToken) ?? 0;
        foreach (var line in lines)
        {
            var receiptLineId = line.ReceiptLineId!.Value;
            var billed = await db.GoodsReceiptLines.AsNoTracking()
                .Where(r => r.ReceiptLineId == receiptLineId && r.OrderId == invoice.OrderId)
                .Select(r => new { r.ItemId, r.AcceptedQuantity, r.BilledQuantity, r.PurchaseOrderLine.UnitPrice })
                .SingleOrDefaultAsync(cancellationToken)
                ?? throw new ErpException(PurchasingErrors.InvoiceLineNotOnOrder); // PUR-11
            await rules.EnsureWholeQuantitiesAsync([new ItemQuantity(billed.ItemId, line.Quantity)], cancellationToken); // CORE-6

            // PUR-11: the billed quantity grows in SQL, never above what was accepted.
            var updated = await db.GoodsReceiptLines
                .Where(r => r.ReceiptLineId == receiptLineId && r.BilledQuantity + line.Quantity <= r.AcceptedQuantity)
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.BilledQuantity, r => r.BilledQuantity + line.Quantity), cancellationToken);
            if (updated != 1)
            {
                throw new ErpException(PurchasingErrors.InvoiceExceedsAccepted);
            }
            db.SupplierInvoiceLines.Add(new SupplierInvoiceLine
            {
                InvoiceId = invoice.InvoiceId,
                LineNo = ++last,
                OrderId = invoice.OrderId,
                ReceiptLineId = receiptLineId,
                ItemId = billed.ItemId,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice ?? billed.UnitPrice,
                TaxRate = line.TaxRate ?? DefaultTaxRate,
            });
        }
        await db.SaveChangesAsync(cancellationToken);

        // PUR-10: the totals are always the sum of the lines plus their tax, rounded per line like the consistency checks.
        await db.Database.ExecuteSqlAsync(
            $"""
            UPDATE purchasing.supplier_invoice i SET subtotal_amount = s.net, tax_amount = s.tax
            FROM (SELECT coalesce(sum(round(quantity * unit_price, 2)), 0) AS net,
                         coalesce(sum(round(round(quantity * unit_price, 2) * tax_rate / 100, 2)), 0) AS tax
                  FROM purchasing.supplier_invoice_line WHERE invoice_id = {invoice.InvoiceId}) s
            WHERE i.invoice_id = {invoice.InvoiceId}
            """, cancellationToken);
    }

    private async Task<SupplierInvoice> LockAsync(int invoiceId, CancellationToken cancellationToken) =>
        await db.SupplierInvoices
            .FromSql($"SELECT * FROM purchasing.supplier_invoice WHERE invoice_id = {invoiceId} FOR NO KEY UPDATE")
            .SingleOrDefaultAsync(cancellationToken)
        ?? throw new ErpException(PurchasingErrors.InvoiceNotFound, invoiceId);

    private static void Require(SupplierInvoice invoice, string action, params string[] statuses)
    {
        if (!statuses.Contains(invoice.Status))
        {
            throw new ErpException(PurchasingErrors.InvoiceStatusInvalid, invoice.InvoiceNo, invoice.Status, action);
        }
    }

    /// <summary>Why a line's price doesn't match, with what credit notes have taken off prices if that isn't enough.</summary>
    internal static string DescribePrice(ThreeWayMatch match, MatchLine line) =>
        string.Create(CultureInfo.InvariantCulture, $"price {line.InvoicePrice} vs order {line.OrderPrice}")
        + (match.PriceCreditedAmount > 0
            ? string.Create(CultureInfo.InvariantCulture, $" with {match.PriceCreditedAmount:0.00} plus {match.PriceCreditedTax:0.00} VAT credited") : "");

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Describe(ThreeWayMatch match) => string.Join("; ", match.Lines.Where(l => !l.Matched).Select(l =>
    {
        var reasons = new List<string>();
        if (!l.PriceMatched)
        {
            reasons.Add(DescribePrice(match, l));
        }
        if (l.QuantityVariance > 0)
        {
            reasons.Add(string.Create(CultureInfo.InvariantCulture, $"billed {l.BilledQuantity} vs kept {l.AcceptedQuantity - l.ReturnedQuantity}"));
        }
        if (l.OrderLineBilledQuantity > l.OrderLineKeptQuantity)
        {
            reasons.Add(string.Create(CultureInfo.InvariantCulture, $"order line billed {l.OrderLineBilledQuantity} vs kept {l.OrderLineKeptQuantity}"));
        }
        return string.Create(CultureInfo.InvariantCulture, $"line {l.LineNo} ({l.ItemCode}) {string.Join(", ", reasons)}");
    }));
}
