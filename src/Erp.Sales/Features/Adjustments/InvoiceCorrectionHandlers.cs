using Erp.Sales.Data;
using Erp.Sales.Errors;
using Erp.Sales.Features.Invoices;
using Erp.Shared.Commands;
using Erp.Shared.Errors;
using Erp.Shared.Rules;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Sales.Features.Adjustments;

internal sealed class InvoiceCorrectionHandlers(
    SalesDbContext db, InvoiceQueries queries, IPostingRules rules, TimeProvider time, ICurrentUser user)
    : ICommandHandler<CancelCustomerInvoice, InvoiceView>,
      ICommandHandler<ReverseCustomerCreditNote, CreditPostingReceipt>
{
    public async Task<InvoiceView> HandleAsync(CancelCustomerInvoice command, CancellationToken ct)
    {
        var invoice = await LockAsync(command.OrderId, command.InvoiceId, ct);
        // Cancelling would change the historical invoice status, so its original posting period must still be open.
        rules.EnsureNotInFuture(invoice.IssuedOn);
        if (invoice.CreditedAmount != invoice.SubtotalAmount + invoice.TaxAmount)
            throw new ErpException(SalesErrors.InvoiceCancelRequiresFullCredit);
        if (invoice.PaidAmount != 0 || invoice.RefundedAmount != 0)
            throw new ErpException(SalesErrors.InvoiceCancelHasPayments);
        if (await db.SalesReturns.AnyAsync(row => row.CreditNote.InvoiceId == invoice.InvoiceId, ct))
            throw new ErpException(SalesErrors.InvoiceCorrectionHasReturn);

        // Restore only the quantity consumed by this invoice, retaining the original issued lines and audit trail.
        var quantities = await db.CustomerInvoiceLines.AsNoTracking().Where(row => row.InvoiceId == invoice.InvoiceId)
            .GroupBy(row => row.OrderLineId).Select(group => new { Id = group.Key, Quantity = group.Sum(row => row.Quantity) })
            .OrderBy(row => row.Id).ToArrayAsync(ct);
        foreach (var line in quantities)
        {
            var changed = await db.SalesOrderLines
                .Where(row => row.OrderId == command.OrderId && row.OrderLineId == line.Id && row.InvoicedQuantity >= line.Quantity)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.InvoicedQuantity, row => row.InvoicedQuantity - line.Quantity), ct);
            if (changed != 1)
                throw new ErpException(SalesErrors.InvoiceOverShipped);
        }
        await db.CustomerInvoices.Where(row => row.InvoiceId == invoice.InvoiceId)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.Status, "CANCELLED"), ct);
        return await queries.GetAsync(command.OrderId, invoice.InvoiceId, ct);
    }

    public async Task<CreditPostingReceipt> HandleAsync(ReverseCustomerCreditNote command, CancellationToken ct)
    {
        var input = command.Input;
        if (string.IsNullOrWhiteSpace(input.CreditNoteNo) || input.CreditNoteNo.Length > 24
            || string.IsNullOrWhiteSpace(input.Reason) || input.Reason.Length > 500)
            throw new ErpException(SalesErrors.AdjustmentInvalid);
        var day = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        rules.EnsureNotInFuture(day);
        var invoice = await LockAsync(command.OrderId, command.InvoiceId, ct);
        var original = await db.CreditNotes.AsNoTracking()
            .SingleOrDefaultAsync(row => row.InvoiceId == invoice.InvoiceId && row.CreditNoteId == command.CreditNoteId, ct)
            ?? throw new ErpException(SalesErrors.CreditNotFound);
        if (original.ReversesCreditNoteId is not null
            || await db.CreditNotes.AnyAsync(row => row.ReversesCreditNoteId == original.CreditNoteId, ct))
            throw new ErpException(SalesErrors.CreditReversalUnavailable);
        if (await db.SalesReturns.AnyAsync(row => row.CreditNoteId == original.CreditNoteId, ct))
            throw new ErpException(SalesErrors.InvoiceCorrectionHasReturn);
        if (day < original.IssuedOn)
            throw new ErpException(SalesErrors.AdjustmentDate);

        var credited = invoice.CreditedAmount - original.SubtotalAmount - original.TaxAmount;
        var total = invoice.SubtotalAmount + invoice.TaxAmount;
        if (invoice.RefundedAmount > Math.Max(invoice.PaidAmount + credited - total, 0))
            throw new ErpException(SalesErrors.CreditReversalLeavesRefund);
        await EnsureReturnsStayCreditedAsync(invoice.InvoiceId, original.CreditNoteId, ct);

        var reversal = new CreditNote
        {
            CreditNoteNo = input.CreditNoteNo.Trim(), Reason = input.Reason.Trim(), IssuedOn = day,
            InvoiceId = invoice.InvoiceId, OrderId = invoice.OrderId, IssuedBy = user.EmployeeId,
            SubtotalAmount = original.SubtotalAmount, TaxAmount = original.TaxAmount,
            ReversesCreditNoteId = original.CreditNoteId,
        };
        await db.CustomerInvoices.Where(row => row.InvoiceId == invoice.InvoiceId)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.CreditedAmount, credited), ct);
        db.CreditNotes.Add(reversal);
        await db.SaveChangesAsync(ct);
        return new(AdjustmentHandlers.ToCredit(reversal, invoice.Order.CurrencyCode), credited,
            total - credited - invoice.PaidAmount + invoice.RefundedAmount);
    }

    private async Task EnsureReturnsStayCreditedAsync(int invoiceId, int originalId, CancellationToken ct)
    {
        // Returned quantities and credit totals are stable under the same order/invoice locks used to post returns.
        var returnedLines = await (from physical in db.SalesReturns.AsNoTracking()
            join bill in db.CustomerInvoiceLines.AsNoTracking()
                on new { physical.CreditNote.InvoiceId, physical.OrderLineId } equals new { bill.InvoiceId, bill.OrderLineId }
            where bill.InvoiceId == invoiceId
            group physical.Quantity by new { bill.OrderLineId, bill.UnitPrice, bill.TaxRate } into line
            select new { Quantity = line.Sum(), line.Key.UnitPrice, line.Key.TaxRate }).ToArrayAsync(ct);
        if (returnedLines.Length == 0)
            return;

        // A price credit can have used headroom later needed by a physical return. Price credits do not
        // identify lines, so compare surviving live invoice-wide credit to the nominal value of all returns.
        // Use the same cumulative per-line rounding as posting; excess net cannot cover a VAT shortfall.
        decimal neededSubtotal = 0, neededTax = 0;
        foreach (var line in returnedLines)
        {
            var value = AdjustmentHandlers.NominalReturnCredit(line.Quantity, line.UnitPrice, line.TaxRate);
            neededSubtotal += value.Subtotal;
            neededTax += value.Tax;
        }

        var remaining = await db.CreditNotes.AsNoTracking()
            .Where(row => row.InvoiceId == invoiceId && row.CreditNoteId != originalId && row.ReversesCreditNoteId == null
                && !db.CreditNotes.Any(reversal => reversal.ReversesCreditNoteId == row.CreditNoteId))
            .GroupBy(row => row.InvoiceId)
            .Select(rows => new { Subtotal = rows.Sum(row => row.SubtotalAmount), Tax = rows.Sum(row => row.TaxAmount) })
            .SingleOrDefaultAsync(ct);
        if ((remaining?.Subtotal ?? 0) < neededSubtotal || (remaining?.Tax ?? 0) < neededTax)
            throw new ErpException(SalesErrors.CreditReversalLeavesReturnShort);
    }

    private async Task<CustomerInvoice> LockAsync(int orderId, int invoiceId, CancellationToken ct)
    {
        // Match other Sales writes: order first, then invoice; avoid invertible locks with returns and issuance.
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM sales.sales_order WHERE order_id = {orderId} FOR NO KEY UPDATE", ct);
        await db.Database.ExecuteSqlAsync($"""
            SELECT 1 FROM sales.customer_invoice WHERE invoice_id = {invoiceId} AND order_id = {orderId} FOR NO KEY UPDATE
            """, ct);
        var invoice = await db.CustomerInvoices.AsNoTracking().Include(row => row.Order)
            .SingleOrDefaultAsync(row => row.InvoiceId == invoiceId && row.OrderId == orderId, ct)
            ?? throw new ErpException(SalesErrors.InvoiceNotFound);
        if (invoice.Status != "ISSUED")
            throw new ErpException(SalesErrors.PaymentInvoiceNotIssued);
        return invoice;
    }
}
