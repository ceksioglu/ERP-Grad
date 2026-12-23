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
    /// A line matches when the receipt line isn't billed for more than was kept (returns settled by a credit note
    /// don't count as billed), the order line isn't billed for more
    /// than was received and kept on all its receipt lines (returns settled by a credit note don't count), and the
    /// price is the order price, or within the tolerance of it (P-10), or the supplier's credit notes on this invoice take
    /// off what it billed above that. With <paramref name="approvedOnly"/>, only invoices someone approved count as billed
    /// on the order line, less the returns credited on those: the payment hold uses that, so an invoice nobody approved
    /// yet neither holds up one that was, nor covers for goods that one billed and still has to credit.
    /// </summary>
    public async Task<ThreeWayMatch> MatchAsync(int id, CancellationToken cancellationToken, bool approvedOnly = false)
    {
        var invoice = await db.SupplierInvoices.AsNoTracking()
            .Where(i => i.InvoiceId == id)
            .Select(i => new { i.InvoiceNo, i.PurchaseOrder.OrderNo, i.CurrencyCode })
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
                l.GoodsReceiptLine.OrderLineId,
                l.GoodsReceiptLine.PurchaseOrderLine.Item.ItemCode,
                OrderedQuantity = l.GoodsReceiptLine.PurchaseOrderLine.Quantity,
                OrderPrice = l.GoodsReceiptLine.PurchaseOrderLine.UnitPrice,
                l.GoodsReceiptLine.AcceptedQuantity,
                l.GoodsReceiptLine.ReturnedQuantity,
                l.GoodsReceiptLine.BilledQuantity,
                l.Quantity,
                l.UnitPrice,
                l.TaxRate,
            })
            .ToListAsync(cancellationToken);

        // The order line as a whole: a return with a replacement lets the line be received, and so billed, again.
        // Billed on live invoices, less returns a credit note has settled, can't exceed what all the line's receipts
        // kept (accepted minus returned). Not what was ordered: that would let replacements be billed twice while the
        // line isn't fully delivered.
        var orderLineIds = rows.Select(r => r.OrderLineId).Distinct().ToList();
        var keptOnOrderLine = await db.GoodsReceiptLines.AsNoTracking()
            .Where(r => orderLineIds.Contains(r.OrderLineId))
            .GroupBy(r => r.OrderLineId)
            .Select(g => new { OrderLineId = g.Key, Quantity = g.Sum(r => r.AcceptedQuantity - r.ReturnedQuantity) })
            .ToDictionaryAsync(x => x.OrderLineId, x => x.Quantity, cancellationToken);
        var billedOnOrderLine = await db.SupplierInvoiceLines.AsNoTracking()
            .Where(l => orderLineIds.Contains(l.GoodsReceiptLine.OrderLineId) && l.SupplierInvoice.Status != "CANCELLED"
                && (!approvedOnly || l.SupplierInvoice.ApprovedBy != null))
            .GroupBy(l => l.GoodsReceiptLine.OrderLineId)
            .Select(g => new { OrderLineId = g.Key, Quantity = g.Sum(l => l.Quantity) })
            .ToDictionaryAsync(x => x.OrderLineId, x => x.Quantity, cancellationToken);
        var creditedReturns = await db.PurchaseReturns.AsNoTracking()
            .Where(r => orderLineIds.Contains(r.GoodsReceiptLine.OrderLineId) && r.CreditNoteId != null
                && (!approvedOnly || r.SupplierCreditNote!.SupplierInvoice.ApprovedBy != null))
            .GroupBy(r => r.GoodsReceiptLine.OrderLineId)
            .Select(g => new { OrderLineId = g.Key, Quantity = g.Sum(r => r.Quantity) })
            .ToDictionaryAsync(x => x.OrderLineId, x => x.Quantity, cancellationToken);

        // The same on the receipt line: billed less its returns a credit note has settled. Goods returned and credited
        // before the invoice is approved are no longer billed, so the invoice can still be approved (or cancelled).
        var receiptLineIds = rows.Select(r => r.ReceiptLineId).Distinct().ToList();
        var creditedOnReceiptLine = await db.PurchaseReturns.AsNoTracking()
            .Where(r => receiptLineIds.Contains(r.ReceiptLineId) && r.CreditNoteId != null)
            .GroupBy(r => r.ReceiptLineId)
            .Select(g => new { ReceiptLineId = g.Key, Quantity = g.Sum(r => r.Quantity) })
            .ToDictionaryAsync(x => x.ReceiptLineId, x => x.Quantity, cancellationToken);

        // PUR-12, P-10: the supplier can correct a price with a credit note. A line billed above the tolerance passes once
        // the invoice's credit notes take off what all such lines billed too much, on the goods not already credited as
        // returned. All of them or none: a note doesn't say which line it's for.
        var (credited, creditedGoods) = await PriceCreditAsync(id,
            [.. rows.Select(r => new BilledLine(r.InvoiceLineId, r.ReceiptLineId, r.Quantity, r.UnitPrice, r.TaxRate))], cancellationToken);
        var tooMuch = rows.ToDictionary(r => r.InvoiceLineId, r =>
        {
            var quantity = r.Quantity - creditedGoods.GetValueOrDefault(r.InvoiceLineId);
            return Money.Net(quantity, r.UnitPrice) - Money.Net(quantity, r.OrderPrice) - Money.PriceTolerance(quantity, r.OrderPrice, invoice.CurrencyCode);
        });
        var creditCoversPrices = credited > 0 && tooMuch.Values.Where(amount => amount > 0).Sum() <= credited;

        var lines = rows.Select(r =>
        {
            var billed = r.BilledQuantity - creditedOnReceiptLine.GetValueOrDefault(r.ReceiptLineId);
            var orderLineBilled = billedOnOrderLine.GetValueOrDefault(r.OrderLineId) - creditedReturns.GetValueOrDefault(r.OrderLineId);
            var orderLineKept = keptOnOrderLine.GetValueOrDefault(r.OrderLineId);
            var quantityVariance = billed - (r.AcceptedQuantity - r.ReturnedQuantity);
            var priceVariance = r.UnitPrice - r.OrderPrice;
            var amountVariance = Money.Net(r.Quantity, r.UnitPrice) - Money.Net(r.Quantity, r.OrderPrice);
            var priceMatched = Math.Abs(amountVariance) <= Money.PriceTolerance(r.Quantity, r.OrderPrice, invoice.CurrencyCode)
                || (priceVariance > 0 && (creditCoversPrices || tooMuch[r.InvoiceLineId] <= 0));
            // A free line (0 on the order and the invoice) costs nothing however much of it is billed or returned, so
            // only its price is checked: a returned free item never holds up paying the rest of the invoice.
            var free = r.OrderPrice == 0 && r.UnitPrice == 0;
            return new MatchLine(r.InvoiceLineId, r.LineNo, r.ReceiptLineId, r.ItemCode, r.OrderedQuantity, r.OrderPrice, r.AcceptedQuantity,
                r.ReturnedQuantity, billed, r.Quantity, r.UnitPrice, quantityVariance, priceVariance, amountVariance,
                orderLineBilled, orderLineKept, priceMatched, free || (quantityVariance <= 0 && priceMatched && orderLineBilled <= orderLineKept));
        }).ToList();
        return new ThreeWayMatch(id, invoice.InvoiceNo, invoice.OrderNo, lines.Count > 0 && lines.All(l => l.Matched), lines, credited);
    }

    private sealed record BilledLine(int InvoiceLineId, int ReceiptLineId, decimal Quantity, decimal UnitPrice, decimal TaxRate);

    /// <summary>
    /// What the credit notes on an invoice take off its prices: their net amounts, less what the returns they settle were
    /// billed for. With how much of each invoice line those returns took: the cheapest with VAT first, as when a note
    /// settles returns (<see cref="CreditNoteHandlers"/>). Goods this invoice didn't bill count at the highest price
    /// they're known by, so a note for returned goods never passes for a price correction.
    /// </summary>
    private async Task<(decimal Credited, Dictionary<int, decimal> CreditedGoods)> PriceCreditAsync(
        int invoiceId, IReadOnlyList<BilledLine> lines, CancellationToken cancellationToken)
    {
        // Neither a reversal nor the note it cancels takes anything off.
        var notes = await db.SupplierCreditNotes.AsNoTracking()
            .Where(c => c.InvoiceId == invoiceId && c.ReversesCreditNoteId == null
                && !db.SupplierCreditNotes.Any(r => r.ReversesCreditNoteId == c.CreditNoteId))
            .SumAsync(c => c.SubtotalAmount, cancellationToken);
        var goods = new Dictionary<int, decimal>();
        if (notes == 0)
        {
            return (0, goods);
        }
        var returns = await db.PurchaseReturns.AsNoTracking()
            .Where(r => r.SupplierCreditNote!.InvoiceId == invoiceId)
            .Select(r => new
            {
                r.ReceiptLineId,
                r.Quantity,
                OrderPrice = r.GoodsReceiptLine.PurchaseOrderLine.UnitPrice,
                HighestBilled = r.GoodsReceiptLine.SupplierInvoiceLines.Where(l => l.SupplierInvoice.Status != "CANCELLED").Max(l => (decimal?)l.UnitPrice),
            })
            .ToListAsync(cancellationToken);
        var returned = 0m;
        foreach (var receiptLine in returns.GroupBy(r => (r.ReceiptLineId, Price: Math.Max(r.OrderPrice, r.HighestBilled ?? 0))))
        {
            var left = receiptLine.Sum(r => r.Quantity);
            foreach (var line in lines.Where(l => l.ReceiptLineId == receiptLine.Key.ReceiptLineId)
                .OrderBy(l => l.UnitPrice * (100 + l.TaxRate)).ThenBy(l => l.UnitPrice).ThenBy(l => l.InvoiceLineId))
            {
                var part = Math.Min(left, line.Quantity);
                goods[line.InvoiceLineId] = part;
                left -= part;
                returned += decimal.Round(part * line.UnitPrice, 2, MidpointRounding.ToZero); // as the note's least amount is
            }
            returned += Money.Net(left, receiptLine.Key.Price);
        }
        return (Math.Max(notes - returned, 0), goods);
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
