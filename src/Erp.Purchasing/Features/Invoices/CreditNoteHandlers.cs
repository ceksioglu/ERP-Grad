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

internal sealed class CreditNoteHandlers(PurchasingDbContext db, ICurrentUser user, TimeProvider time, IPostingRules rules, InvoiceQueries queries)
    : ICommandHandler<IssueCreditNote, CreditNoteDetails>,
      ICommandHandler<ReverseCreditNote, CreditNoteDetails>
{
    public async Task<CreditNoteDetails> HandleAsync(IssueCreditNote command, CancellationToken cancellationToken)
    {
        var request = command.Request;
        var invoice = await LockAsync(command.InvoiceId, cancellationToken);
        if (invoice.Status == "CANCELLED")
        {
            throw new ErpException(PurchasingErrors.InvoiceStatusInvalid, invoice.InvoiceNo, invoice.Status, "credited");
        }
        rules.EnsureNotInFuture(request.IssuedOn!.Value);
        if (request.IssuedOn.Value < invoice.IssuedOn)
        {
            throw new ErpException(PurchasingErrors.CreditNoteBeforeInvoice, Day(request.IssuedOn.Value), invoice.InvoiceNo, Day(invoice.IssuedOn)); // PUR-19
        }
        var (subtotal, tax) = (request.SubtotalAmount!.Value, request.TaxAmount!.Value);
        Money.EnsureCents(subtotal, tax);
        var amount = subtotal + tax;
        if (amount <= 0)
        {
            throw new ErpException(PurchasingErrors.AmountInvalid);
        }
        // A return counts as settled once a credit note is linked to it, which lifts the payment hold (PUR-12). So a
        // note settles returns only when it credits their full value, net and VAT, as billed: a partial credit can be
        // recorded without linking the returns, and they stay unsettled until a note covers them.
        var returnIds = (request.ReturnIds ?? []).Distinct().Order().ToList();
        if (returnIds.Count > 0)
        {
            // The order FOR NO KEY UPDATE, as when a note is reversed: two notes on different invoices of the order can't
            // both count the same billed goods.
            await db.Database.ExecuteSqlAsync(
                $"SELECT 1 FROM purchasing.purchase_order WHERE order_id = {invoice.OrderId} FOR NO KEY UPDATE", cancellationToken);
            var (returnsNet, returnsTax) = await ReturnsValueAsync(invoice, returnIds, cancellationToken);
            if (subtotal < returnsNet || tax < returnsTax)
            {
                throw new ErpException(PurchasingErrors.CreditNoteBelowReturns,
                    Cents(subtotal), Cents(tax), Cents(returnsNet), Cents(returnsTax));
            }
        }
        var creditNoteNo = request.CreditNoteNo!.Trim();
        if (await db.SupplierCreditNotes.AnyAsync(c => c.SupplierId == invoice.SupplierId && c.CreditNoteNo == creditNoteNo, cancellationToken))
        {
            throw new ErpException(PurchasingErrors.CreditNoteNumberTaken); // PUR-9, as for invoices; the unique key catches a race
        }
        // PUR-19: credit notes never add up to more than the invoice total; credited_within_total catches a race.
        var updated = await db.SupplierInvoices
            .Where(i => i.InvoiceId == invoice.InvoiceId && i.CreditedAmount + amount <= i.SubtotalAmount + i.TaxAmount)
            .ExecuteUpdateAsync(set => set.SetProperty(i => i.CreditedAmount, i => i.CreditedAmount + amount), cancellationToken);
        if (updated != 1)
        {
            throw new ErpException(PurchasingErrors.CreditNoteExceedsTotal);
        }
        var note = new SupplierCreditNote
        {
            CreditNoteNo = creditNoteNo,
            InvoiceId = invoice.InvoiceId,
            OrderId = invoice.OrderId,
            SupplierId = invoice.SupplierId,
            IssuedOn = request.IssuedOn!.Value,
            Reason = request.Reason!.Trim(),
            SubtotalAmount = subtotal,
            TaxAmount = tax,
            RecordedBy = user.EmployeeId,
        };
        db.SupplierCreditNotes.Add(note);
        await db.SaveChangesAsync(cancellationToken);

        // Link the returns this note settles: unlinked ones on the same order only.
        foreach (var returnId in returnIds)
        {
            var linked = await db.PurchaseReturns
                .Where(r => r.ReturnId == returnId && r.OrderId == invoice.OrderId && r.CreditNoteId == null)
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.CreditNoteId, note.CreditNoteId), cancellationToken);
            if (linked != 1)
            {
                throw new ErpException(PurchasingErrors.CreditNoteReturnInvalid, returnId);
            }
        }
        return await queries.GetCreditNoteAsync(invoice.InvoiceId, note.CreditNoteId, cancellationToken);
    }

    /// <summary>
    /// The least a note on this invoice must credit to settle these returns: what was billed for the goods, on every
    /// invoice that isn't cancelled, approved or not. Goods nobody billed yet count at the order price and the default VAT.
    /// Once credit notes have corrected this invoice's prices (P-10), the supplier credits what comes back at the corrected
    /// price, so its goods count at the order price where that's lower. The match still adds up all its notes, so they
    /// have to cover both, and the last goods to go back take whatever the correction left.
    /// </summary>
    private async Task<(decimal Net, decimal Tax)> ReturnsValueAsync(SupplierInvoice invoice, List<int> returnIds, CancellationToken cancellationToken)
    {
        // These returns, and those of the order that a note on any of its invoices has settled (a reversed note settles none).
        var returns = await db.PurchaseReturns.AsNoTracking()
            .Where(r => r.OrderId == invoice.OrderId && (returnIds.Contains(r.ReturnId) || r.CreditNoteId != null))
            .Select(r => new
            {
                r.ReceiptLineId,
                r.Quantity,
                OrderPrice = r.GoodsReceiptLine.PurchaseOrderLine.UnitPrice,
                Requested = returnIds.Contains(r.ReturnId),
                r.CreditNoteId,
                InvoiceId = returnIds.Contains(r.ReturnId) ? invoice.InvoiceId : r.SupplierCreditNote!.InvoiceId,
            })
            .ToListAsync(cancellationToken);
        var billed = (await db.SupplierInvoiceLines.AsNoTracking()
                .Where(l => l.OrderId == invoice.OrderId && l.SupplierInvoice.Status != "CANCELLED")
                .Select(l => new { l.InvoiceLineId, l.ReceiptLineId, l.InvoiceId, l.Quantity, l.UnitPrice, l.TaxRate })
                .ToListAsync(cancellationToken))
            .ToLookup(l => l.ReceiptLineId);
        var match = await queries.MatchAsync(invoice.InvoiceId, cancellationToken);
        var corrected = match.PriceCreditedAmount > 0 && match.Lines.All(l => l.PriceMatched);

        // When each receipt line was billed at one price and VAT rate, earlier notes make no difference to what these
        // returns are worth. Otherwise they do, so take in the notes that settled returns on the same receipt lines, whatever invoice they
        // are on, and the other receipt lines those notes cover, until nothing is added.
        var receiptLines = returns.Where(r => r.Requested).Select(r => r.ReceiptLineId).ToHashSet();
        var notes = new HashSet<int>();
        if (receiptLines.Any(id => billed[id].Select(l => (l.UnitPrice, l.TaxRate)).Distinct().Count() > 1))
        {
            int before;
            do
            {
                before = notes.Count;
                notes.UnionWith(returns.Where(r => !r.Requested && receiptLines.Contains(r.ReceiptLineId)).Select(r => r.CreditNoteId!.Value));
                receiptLines.UnionWith(returns.Where(r => !r.Requested && notes.Contains(r.CreditNoteId!.Value)).Select(r => r.ReceiptLineId));
            }
            while (notes.Count > before);
        }

        // Which of the billed goods went back isn't recorded, so the rule is: a return takes goods billed on the invoice its
        // note is on, then on the others, each time the cheapest with VAT first. Each billed quantity is taken once, whatever
        // invoices the notes are on, and keeps its own price and VAT rate.
        // Rounded down to the cent per invoice line, like the invoice rounds per line, then added up: suppliers work
        // out the VAT on the note's total, so rounding each return, or all of them at once, could ask for a cent
        // more than was billed and leave returns that no note can settle.
        static decimal Cent(decimal amount) => decimal.Round(amount, 2, MidpointRounding.ToZero);
        var (net, tax) = (0m, 0m);
        foreach (var receiptLine in returns
            .Where(r => r.Requested || (r.CreditNoteId is { } note && notes.Contains(note)))
            .GroupBy(r => (r.ReceiptLineId, r.OrderPrice)))
        {
            var lines = billed[receiptLine.Key.ReceiptLineId]
                .OrderBy(l => l.UnitPrice * (100 + l.TaxRate)).ThenBy(l => l.UnitPrice).ThenBy(l => l.InvoiceLineId)
                .ToList();
            var taken = new decimal[lines.Count];
            decimal Take(decimal quantity, int? onInvoice)
            {
                for (var i = 0; i < lines.Count; i++)
                {
                    if (onInvoice is null || lines[i].InvoiceId == onInvoice)
                    {
                        var part = Math.Min(quantity, lines[i].Quantity - taken[i]);
                        taken[i] += part;
                        quantity -= part;
                    }
                }
                return quantity;
            }
            var notOnOwnInvoice = receiptLine.GroupBy(r => r.InvoiceId).ToList().Sum(g => Take(g.Sum(r => r.Quantity), g.Key));
            var notBilled = Take(notOnOwnInvoice, null);
            net += Cent(notBilled * receiptLine.Key.OrderPrice);
            tax += Cent(notBilled * receiptLine.Key.OrderPrice * InvoiceHandlers.DefaultTaxRate / 100);
            for (var i = 0; i < lines.Count; i++)
            {
                var price = corrected && lines[i].InvoiceId == invoice.InvoiceId ? Math.Min(lines[i].UnitPrice, receiptLine.Key.OrderPrice) : lines[i].UnitPrice;
                net += Cent(taken[i] * price);
                tax += Cent(taken[i] * price * lines[i].TaxRate / 100);
            }
        }

        // What the notes taken in have credited already is no longer to be credited.
        var credited = await db.SupplierCreditNotes.AsNoTracking()
            .Where(c => notes.Contains(c.CreditNoteId))
            .Select(c => new { c.SubtotalAmount, c.TaxAmount })
            .ToListAsync(cancellationToken);
        (net, tax) = (Math.Max(net - credited.Sum(c => c.SubtotalAmount), 0), Math.Max(tax - credited.Sum(c => c.TaxAmount), 0));
        if (corrected)
        {
            // The price stays corrected for what is kept. When nothing is, this takes in what the correction left within the
            // tolerance too, so nothing stays payable for goods that all went back.
            var price = await queries.PriceCreditAsync(invoice.InvoiceId, returnIds, cancellationToken);
            (net, tax) = (Math.Max(net, price.NeededNet - price.Net), Math.Max(tax, price.NeededTax - price.Tax));
        }
        return (net, tax);
    }

    public async Task<CreditNoteDetails> HandleAsync(ReverseCreditNote command, CancellationToken cancellationToken)
    {
        var invoice = await LockAsync(command.InvoiceId, cancellationToken);
        var original = await db.SupplierCreditNotes.AsNoTracking()
            .SingleOrDefaultAsync(c => c.CreditNoteId == command.CreditNoteId && c.InvoiceId == invoice.InvoiceId, cancellationToken)
            ?? throw new ErpException(PurchasingErrors.CreditNoteNotFound, command.CreditNoteId);
        if (original.ReversesCreditNoteId is not null)
        {
            throw new ErpException(PurchasingErrors.CreditNoteReversalFinal, original.CreditNoteNo);
        }
        if (await db.SupplierCreditNotes.AnyAsync(c => c.ReversesCreditNoteId == original.CreditNoteId, cancellationToken))
        {
            throw new ErpException(PurchasingErrors.CreditNoteAlreadyReversed);
        }
        // The order FOR NO KEY UPDATE: approvals and payments on its invoices hold it FOR SHARE while they check the
        // order-line cap, so they see either the credit or its reversal, never a mix (PUR-12).
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM purchasing.purchase_order WHERE order_id = {invoice.OrderId} FOR NO KEY UPDATE", cancellationToken);
        var amount = original.SubtotalAmount + original.TaxAmount;
        if (invoice.RefundedAmount > Math.Max(invoice.PaidAmount + invoice.CreditedAmount - amount - invoice.SubtotalAmount - invoice.TaxAmount, 0))
        {
            throw new ErpException(PurchasingErrors.ReversalLeavesRefund, invoice.InvoiceNo); // PUR-19
        }
        await db.SupplierInvoices.Where(i => i.InvoiceId == invoice.InvoiceId)
            .ExecuteUpdateAsync(set => set.SetProperty(i => i.CreditedAmount, i => i.CreditedAmount - amount), cancellationToken);
        var reversal = new SupplierCreditNote
        {
            CreditNoteNo = await ReversalNumberAsync(invoice.SupplierId, original.CreditNoteNo, cancellationToken),
            InvoiceId = invoice.InvoiceId,
            OrderId = invoice.OrderId,
            SupplierId = invoice.SupplierId,
            IssuedOn = DateOnly.FromDateTime(time.GetLocalNow().DateTime),
            Reason = $"Reversal of {original.CreditNoteNo}",
            SubtotalAmount = original.SubtotalAmount,
            TaxAmount = original.TaxAmount,
            RecordedBy = user.EmployeeId,
            ReversesCreditNoteId = original.CreditNoteId,
        };
        db.SupplierCreditNotes.Add(reversal);
        await db.SaveChangesAsync(cancellationToken);
        // Its returns are no longer settled: a new credit note can take them (and the three-way match counts them again).
        await db.PurchaseReturns.Where(r => r.CreditNoteId == original.CreditNoteId)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.CreditNoteId, (int?)null), cancellationToken);
        return await queries.GetCreditNoteAsync(invoice.InvoiceId, reversal.CreditNoteId, cancellationToken);
    }

    /// <summary>
    /// The original's number with -R, or -R2, -R3 ... when the supplier already used that number for another of its
    /// credit notes (PUR-9: numbers are unique per supplier). Numbers are at most 50 characters (the column), so a long
    /// original is shortened to make room for the suffix. Only this invoice is locked: if a note on another of the
    /// supplier's invoices takes the same number at the same moment, the unique key refuses one of them.
    /// </summary>
    private async Task<string> ReversalNumberAsync(int supplierId, string originalNo, CancellationToken cancellationToken)
    {
        var taken = (await db.SupplierCreditNotes.AsNoTracking()
                .Where(c => c.SupplierId == supplierId)
                .Select(c => c.CreditNoteNo)
                .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.Ordinal);
        for (var n = 1; ; n++)
        {
            var suffix = n == 1 ? "-R" : string.Create(CultureInfo.InvariantCulture, $"-R{n}");
            var number = originalNo[..Math.Min(originalNo.Length, MaxCreditNoteNo - suffix.Length)] + suffix;
            if (!taken.Contains(number))
            {
                return number;
            }
        }
    }

    private const int MaxCreditNoteNo = 50; // supplier_credit_note.credit_note_no is VARCHAR(50)

    private async Task<SupplierInvoice> LockAsync(int invoiceId, CancellationToken cancellationToken) =>
        await db.SupplierInvoices
            .FromSql($"SELECT * FROM purchasing.supplier_invoice WHERE invoice_id = {invoiceId} FOR NO KEY UPDATE")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken)
        ?? throw new ErpException(PurchasingErrors.InvoiceNotFound, invoiceId);

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Cents(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);
}
