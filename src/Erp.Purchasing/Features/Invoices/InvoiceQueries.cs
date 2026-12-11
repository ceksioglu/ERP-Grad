using Erp.Purchasing.Data;
using Erp.Purchasing.Errors;
using Erp.Purchasing.Features.Common;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Microsoft.EntityFrameworkCore;

namespace Erp.Purchasing.Features.Invoices;

/// <summary>Reads supplier invoices and their three-way match.</summary>
public sealed class InvoiceQueries(PurchasingDbContext db)
{
    public async Task<InvoiceDetails> GetAsync(int id, CancellationToken cancellationToken)
    {
        var invoice = await db.SupplierInvoices.AsNoTracking()
            .Where(i => i.InvoiceId == id)
            .Select(i => new { Invoice = i, i.PurchaseOrder.OrderNo })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new ErpException(PurchasingErrors.InvoiceNotFound, id);
        var lines = (await db.SupplierInvoiceLines.AsNoTracking()
                .Where(l => l.InvoiceId == id)
                .OrderBy(l => l.LineNo)
                .Select(l => new { Line = l, l.GoodsReceiptLine.PurchaseOrderLine.Item.ItemCode })
                .ToListAsync(cancellationToken))
            .Select(x =>
            {
                var net = Money.Net(x.Line.Quantity, x.Line.UnitPrice);
                return new InvoiceLineDetails(x.Line.InvoiceLineId, x.Line.LineNo, x.Line.ReceiptLineId, x.Line.ItemId, x.ItemCode,
                    x.Line.Quantity, x.Line.UnitPrice, x.Line.TaxRate, net, Money.Tax(net, x.Line.TaxRate));
            })
            .ToList();
        var i = invoice.Invoice;
        var total = i.SubtotalAmount + i.TaxAmount;
        return new InvoiceDetails(
            i.InvoiceId, i.InvoiceNo, i.OrderId, invoice.OrderNo, i.SupplierId, i.CurrencyCode, i.IssuedOn, i.DueOn, i.SubtotalAmount, i.TaxAmount,
            total, i.PaidAmount, i.CreditedAmount, i.RefundedAmount, BalanceDue(total, i.CreditedAmount, i.PaidAmount, i.RefundedAmount),
            i.Status, i.RecordedBy, i.ApprovedBy, lines);
    }

    public Task<Paged<InvoiceSummary>> ListAsync(string? status, int? supplierId, int? orderId, PageRequest paging, CancellationToken cancellationToken) =>
        db.SupplierInvoices.AsNoTracking()
            .Where(i => (status == null || i.Status == status) && (supplierId == null || i.SupplierId == supplierId) && (orderId == null || i.OrderId == orderId))
            .OrderByDescending(i => i.InvoiceId)
            .Select(i => new InvoiceSummary(i.InvoiceId, i.InvoiceNo, i.OrderId, i.SupplierId, i.CurrencyCode, i.IssuedOn, i.DueOn,
                i.SubtotalAmount + i.TaxAmount, i.SubtotalAmount + i.TaxAmount - i.CreditedAmount - i.PaidAmount + i.RefundedAmount, i.Status))
            .ToPageAsync(paging, cancellationToken);

    /// <summary>
    /// PUR-12: every line of the invoice against its receipt line and order line, from the stored figures only.
    /// A line matches when the receipt line isn't billed for more than was kept and the price is the order price.
    /// </summary>
    public async Task<ThreeWayMatch> MatchAsync(int id, CancellationToken cancellationToken)
    {
        var invoice = await db.SupplierInvoices.AsNoTracking()
            .Where(i => i.InvoiceId == id)
            .Select(i => new { i.InvoiceNo, i.PurchaseOrder.OrderNo })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new ErpException(PurchasingErrors.InvoiceNotFound, id);
        var rows = await db.SupplierInvoiceLines.AsNoTracking()
            .Where(l => l.InvoiceId == id)
            .OrderBy(l => l.LineNo)
            .Select(l => new
            {
                l.InvoiceLineId,
                l.LineNo,
                l.ReceiptLineId,
                l.GoodsReceiptLine.PurchaseOrderLine.Item.ItemCode,
                OrderedQuantity = l.GoodsReceiptLine.PurchaseOrderLine.Quantity,
                OrderPrice = l.GoodsReceiptLine.PurchaseOrderLine.UnitPrice,
                l.GoodsReceiptLine.AcceptedQuantity,
                l.GoodsReceiptLine.ReturnedQuantity,
                l.GoodsReceiptLine.BilledQuantity,
                l.Quantity,
                l.UnitPrice,
            })
            .ToListAsync(cancellationToken);
        var lines = rows.Select(r =>
        {
            var quantityVariance = r.BilledQuantity - (r.AcceptedQuantity - r.ReturnedQuantity);
            var priceVariance = r.UnitPrice - r.OrderPrice;
            var amountVariance = Money.Net(r.Quantity, r.UnitPrice) - Money.Net(r.Quantity, r.OrderPrice);
            return new MatchLine(r.InvoiceLineId, r.LineNo, r.ReceiptLineId, r.ItemCode, r.OrderedQuantity, r.OrderPrice, r.AcceptedQuantity,
                r.ReturnedQuantity, r.BilledQuantity, r.Quantity, r.UnitPrice, quantityVariance, priceVariance, amountVariance,
                quantityVariance <= 0 && priceVariance == 0);
        }).ToList();
        return new ThreeWayMatch(id, invoice.InvoiceNo, invoice.OrderNo, lines.Count > 0 && lines.All(l => l.Matched), lines);
    }

    /// <summary>The invoice's credit notes and their reversals, oldest first.</summary>
    public async Task<IReadOnlyList<CreditNoteDetails>> ListCreditNotesAsync(int invoiceId, CancellationToken cancellationToken)
    {
        if (!await db.SupplierInvoices.AnyAsync(i => i.InvoiceId == invoiceId, cancellationToken))
        {
            throw new ErpException(PurchasingErrors.InvoiceNotFound, invoiceId);
        }
        return await CreditNotes(invoiceId).ToListAsync(cancellationToken);
    }

    public async Task<CreditNoteDetails> GetCreditNoteAsync(int invoiceId, int creditNoteId, CancellationToken cancellationToken) =>
        await CreditNotes(invoiceId, creditNoteId).SingleOrDefaultAsync(cancellationToken)
        ?? throw new ErpException(PurchasingErrors.CreditNoteNotFound, creditNoteId);

    private IQueryable<CreditNoteDetails> CreditNotes(int invoiceId, int? creditNoteId = null) =>
        db.SupplierCreditNotes.AsNoTracking()
            .Where(c => c.InvoiceId == invoiceId && (creditNoteId == null || c.CreditNoteId == creditNoteId))
            .OrderBy(c => c.CreditNoteId)
            .Select(c => new CreditNoteDetails(
                c.CreditNoteId, c.CreditNoteNo, c.InvoiceId, c.IssuedOn, c.Reason, c.SubtotalAmount, c.TaxAmount, c.SubtotalAmount + c.TaxAmount,
                c.RecordedBy, c.ReversesCreditNoteId,
                db.SupplierCreditNotes.Where(r => r.ReversesCreditNoteId == c.CreditNoteId).Select(r => (int?)r.CreditNoteId).FirstOrDefault(),
                c.PurchaseReturns.OrderBy(r => r.ReturnId).Select(r => r.ReturnId).ToList()));

    /// <summary>What is still owed: total - credited - paid + refunded (PUR-19).</summary>
    internal static decimal BalanceDue(decimal total, decimal credited, decimal paid, decimal refunded) => total - credited - paid + refunded;
}
