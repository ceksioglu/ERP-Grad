using Erp.Sales.Data;
using Erp.Sales.Errors;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Sales.Features.Adjustments;

public sealed class AdjustmentQueries(SalesDbContext db, ICurrentUser user)
{
    public async Task<Paged<CreditNoteView>> ListCreditsAsync(int orderId, int invoiceId, PageRequest paging, CancellationToken ct)
    {
        _ = user.EmployeeId;
        var currency = await db.CustomerInvoices.Where(row => row.OrderId == orderId && row.InvoiceId == invoiceId)
            .Select(row => row.Order.CurrencyCode).SingleOrDefaultAsync(ct)
            ?? throw new ErpException(SalesErrors.InvoiceNotFound);
        var page = await db.CreditNotes.AsNoTracking().Include(row => row.SalesReturns)
            .Where(row => row.InvoiceId == invoiceId)
            .OrderByDescending(row => row.CreditNoteId)
            .ToPageAsync(paging, ct);
        return new([.. page.Items.Select(note => AdjustmentHandlers.ToCredit(note, currency))], page.Page, page.PageSize, page.Total);
    }

    public async Task<CreditNoteView> GetCreditAsync(int orderId, int invoiceId, int creditNoteId, CancellationToken ct)
    {
        _ = user.EmployeeId;
        var note = await db.CreditNotes.AsNoTracking().Include(row => row.CustomerInvoice).ThenInclude(row => row.Order)
            .Include(row => row.SalesReturns)
            .SingleOrDefaultAsync(row => row.OrderId == orderId && row.InvoiceId == invoiceId && row.CreditNoteId == creditNoteId, ct)
            ?? throw new ErpException(SalesErrors.CreditNotFound);
        return AdjustmentHandlers.ToCredit(note, note.CustomerInvoice.Order.CurrencyCode);
    }

    public async Task<RefundReceipt> GetRefundAsync(int orderId, int invoiceId, int refundId, CancellationToken ct)
    {
        _ = user.EmployeeId;
        var refund = await db.CustomerPayments.AsNoTracking().Include(row => row.Invoice).ThenInclude(row => row.Order)
            .SingleOrDefaultAsync(row => row.Invoice.OrderId == orderId && row.InvoiceId == invoiceId
                && row.PaymentId == refundId && row.PaymentType == "REFUND" && row.ReversesPaymentId == null, ct)
            ?? throw new ErpException(SalesErrors.PaymentNotFound);
        return AdjustmentHandlers.ToRefund(refund, refund.Invoice.Order.CurrencyCode, refund.Invoice.RefundedAmount,
            AdjustmentHandlers.Balance(refund.Invoice));
    }
}
