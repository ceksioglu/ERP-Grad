using Erp.Purchasing.Data;
using Erp.Purchasing.Errors;
using Erp.Purchasing.Features.Common;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Microsoft.EntityFrameworkCore;

namespace Erp.Purchasing.Features.Orders;

/// <summary>Reads purchase orders.</summary>
public sealed class OrderQueries(PurchasingDbContext db)
{
    public async Task<OrderDetails> GetAsync(int id, CancellationToken cancellationToken)
    {
        var order = await db.PurchaseOrders.AsNoTracking()
            .Where(o => o.OrderId == id)
            .Select(o => new { Order = o, o.Supplier.SupplierName })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new ErpException(PurchasingErrors.OrderNotFound, id);
        var lines = (await db.PurchaseOrderLines.AsNoTracking()
                .Where(l => l.OrderId == id)
                .OrderBy(l => l.LineNo)
                .Select(l => new { Line = l, l.Item.ItemCode, l.Item.ItemName })
                .ToListAsync(cancellationToken))
            .Select(x => new OrderLineDetails(
                x.Line.OrderLineId, x.Line.LineNo, x.Line.RequisitionLineId, x.Line.ItemId, x.ItemCode, x.ItemName,
                x.Line.Quantity, x.Line.UnitPrice, x.Line.ReceivedQuantity, x.Line.Quantity - x.Line.ReceivedQuantity,
                Money.Net(x.Line.Quantity, x.Line.UnitPrice)))
            .ToList();
        var o = order.Order;
        return new OrderDetails(
            o.OrderId, o.OrderNo, o.SupplierId, order.SupplierName, o.OrderedOn, o.ExpectedOn, o.PaymentTermsDays, o.CurrencyCode,
            o.Status, o.CreatedBy, o.ApprovedBy, o.ShippingAddress, o.Notes, lines.Sum(l => l.NetAmount), lines);
    }

    public Task<Paged<OrderSummary>> ListAsync(string? status, int? supplierId, PageRequest paging, CancellationToken cancellationToken) =>
        db.PurchaseOrders.AsNoTracking()
            .Where(o => (status == null || o.Status == status) && (supplierId == null || o.SupplierId == supplierId))
            .OrderByDescending(o => o.OrderId)
            .Select(o => new OrderSummary(o.OrderId, o.OrderNo, o.SupplierId, o.Supplier.SupplierName, o.OrderedOn, o.ExpectedOn, o.CurrencyCode, o.Status))
            .ToPageAsync(paging, cancellationToken);
}
