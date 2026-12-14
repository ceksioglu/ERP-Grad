using Erp.Purchasing.Data;
using Erp.Purchasing.Errors;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Microsoft.EntityFrameworkCore;

namespace Erp.Purchasing.Features.Receipts;

/// <summary>Reads goods receipts.</summary>
public sealed class ReceiptQueries(PurchasingDbContext db)
{
    public async Task<ReceiptDetails> GetAsync(int id, CancellationToken cancellationToken)
    {
        var receipt = await db.GoodsReceipts.AsNoTracking()
            .Where(r => r.ReceiptId == id)
            .Select(r => new { Receipt = r, r.Order.OrderNo, r.Order.Status })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new ErpException(PurchasingErrors.ReceiptNotFound, id);
        var lines = await db.GoodsReceiptLines.AsNoTracking()
            .Where(l => l.ReceiptId == id)
            .OrderBy(l => l.LineNo)
            .Select(l => new ReceiptLineDetails(
                l.ReceiptLineId, l.LineNo, l.OrderLineId, l.ItemId, l.PurchaseOrderLine.Item.ItemCode, l.AcceptedQuantity, l.RejectedQuantity,
                l.AcceptedQuantity + l.RejectedQuantity, l.RejectionReason, l.MovementId, l.BilledQuantity, l.ReturnedQuantity))
            .ToListAsync(cancellationToken);
        var r = receipt.Receipt;
        return new ReceiptDetails(
            r.ReceiptId, r.ReceiptNo, r.OrderId, receipt.OrderNo, r.LocationId, r.DeliveryNoteNo, r.ReceivedOn, r.ReceivedBy, r.InspectedBy,
            r.Notes, receipt.Status, lines);
    }

    public Task<Paged<ReceiptSummary>> ListAsync(int? orderId, PageRequest paging, CancellationToken cancellationToken) =>
        db.GoodsReceipts.AsNoTracking()
            .Where(r => orderId == null || r.OrderId == orderId)
            .OrderByDescending(r => r.ReceiptId)
            .Select(r => new ReceiptSummary(r.ReceiptId, r.ReceiptNo, r.OrderId, r.Order.OrderNo, r.LocationId, r.DeliveryNoteNo, r.ReceivedOn))
            .ToPageAsync(paging, cancellationToken);
}
