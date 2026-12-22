using Erp.Sales.Data;
using Erp.Sales.Errors;
using Erp.Shared.Errors;
using Microsoft.EntityFrameworkCore;

namespace Erp.Sales.Features.Orders;

public sealed class ShipmentDocumentQueries(SalesDbContext db)
{
    private IQueryable<ShipmentDocumentView> ForOrder(int orderId) =>
        db.Database.SqlQuery<ShipmentDocumentView>($"""
            SELECT document_id AS "DocumentId", order_id AS "OrderId", order_line_id AS "OrderLineId",
                location_id AS "LocationId", prepared_quantity AS "PreparedQuantity", created_by AS "CreatedBy",
                responsible_employee_id AS "ResponsibleEmployeeId", shipment_id AS "ShipmentId",
                actual_quantity AS "ActualQuantity", completed_by AS "CompletedBy", completed_on AS "CompletedOn"
            FROM sales.shipment_document WHERE order_id={orderId}
            """);

    public async Task<ShipmentDocumentView> GetAsync(int orderId, int documentId, CancellationToken ct) =>
        await ForOrder(orderId).SingleOrDefaultAsync(doc => doc.DocumentId == documentId, ct)
            ?? throw new ErpException(SalesErrors.ShipmentDocumentNotFound);

    public async Task<IReadOnlyList<ShipmentDocumentView>> ListAsync(int orderId, CancellationToken ct)
    {
        var documents = await ForOrder(orderId).OrderBy(doc => doc.DocumentId).ToListAsync(ct);
        if (documents.Count == 0 && !await db.SalesOrders.AnyAsync(order => order.OrderId == orderId, ct))
            throw new ErpException(SalesErrors.OrderNotFound);
        return documents;
    }
}
