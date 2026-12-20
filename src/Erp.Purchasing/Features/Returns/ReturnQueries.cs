using System.Linq.Expressions;
using Erp.Purchasing.Data;
using Erp.Purchasing.Errors;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Microsoft.EntityFrameworkCore;

namespace Erp.Purchasing.Features.Returns;

/// <summary>Reads returns to suppliers.</summary>
public sealed class ReturnQueries(PurchasingDbContext db)
{
    private static readonly Expression<Func<PurchaseReturn, ReturnDetails>> Details = r => new ReturnDetails(
        r.ReturnId, r.OrderId, r.ReceiptLineId, r.ItemId, r.LocationId, r.Quantity, r.MovementId, r.Reason, r.CreditNoteId);

    public async Task<ReturnDetails> GetAsync(int id, CancellationToken cancellationToken) =>
        await db.PurchaseReturns.AsNoTracking().Where(r => r.ReturnId == id).Select(Details).SingleOrDefaultAsync(cancellationToken)
        ?? throw new ErpException(PurchasingErrors.ReturnNotFound, id);

    public Task<Paged<ReturnDetails>> ListAsync(int? orderId, PageRequest paging, CancellationToken cancellationToken) =>
        db.PurchaseReturns.AsNoTracking()
            .Where(r => orderId == null || r.OrderId == orderId)
            .OrderByDescending(r => r.ReturnId)
            .Select(Details)
            .ToPageAsync(paging, cancellationToken);
}
