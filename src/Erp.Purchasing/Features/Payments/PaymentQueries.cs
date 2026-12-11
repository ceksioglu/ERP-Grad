using Erp.Purchasing.Data;
using Erp.Purchasing.Errors;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Microsoft.EntityFrameworkCore;

namespace Erp.Purchasing.Features.Payments;

/// <summary>Reads supplier payments and refunds.</summary>
public sealed class PaymentQueries(PurchasingDbContext db)
{
    public async Task<PaymentDetails> GetAsync(int id, CancellationToken cancellationToken)
    {
        var p = await db.SupplierPayments.AsNoTracking().SingleOrDefaultAsync(p => p.PaymentId == id, cancellationToken)
            ?? throw new ErpException(PurchasingErrors.PaymentNotFound, id);
        var reversedBy = await db.SupplierPayments.AsNoTracking()
            .Where(r => r.ReversesPaymentId == id).Select(r => (int?)r.PaymentId).SingleOrDefaultAsync(cancellationToken);
        var allocations = await db.SupplierPaymentAllocations.AsNoTracking()
            .Where(a => a.PaymentId == id)
            .OrderBy(a => a.AllocationId)
            .Select(a => new AllocationDetails(a.AllocationId, a.InvoiceId, a.SupplierInvoice.InvoiceNo, a.Amount))
            .ToListAsync(cancellationToken);
        return new PaymentDetails(p.PaymentId, p.PaymentNo, p.SupplierId, p.PaymentType, p.PaidOn, p.PaymentMethod, p.BankReference,
            p.CurrencyCode, p.Amount, p.AllocatedAmount, p.RecordedBy, p.ReversesPaymentId, reversedBy, allocations);
    }

    public Task<Paged<PaymentSummary>> ListAsync(int? supplierId, int? invoiceId, PageRequest paging, CancellationToken cancellationToken) =>
        db.SupplierPayments.AsNoTracking()
            .Where(p => (supplierId == null || p.SupplierId == supplierId)
                && (invoiceId == null || p.SupplierPaymentAllocations.Any(a => a.InvoiceId == invoiceId)))
            .OrderByDescending(p => p.PaymentId)
            .Select(p => new PaymentSummary(p.PaymentId, p.PaymentNo, p.SupplierId, p.PaymentType, p.PaidOn, p.CurrencyCode, p.Amount, p.ReversesPaymentId))
            .ToPageAsync(paging, cancellationToken);
}
