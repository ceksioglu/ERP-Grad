using Erp.Sales.Data;
using Erp.Sales.Errors;
using Erp.Shared.Errors;
using Microsoft.EntityFrameworkCore;

namespace Erp.Sales.Features.Orders;

public sealed class ShipmentDocumentQueries(SalesDbContext db)
{
    private IQueryable<ShipmentDocumentView> ForOrder(int orderId) =>
        db.Database.SqlQuery<ShipmentDocumentView>($"""
            SELECT d.document_id AS "DocumentId", d.order_id AS "OrderId", d.order_line_id AS "OrderLineId",
                d.location_id AS "LocationId", d.prepared_quantity AS "PreparedQuantity", d.created_by AS "CreatedBy",
                d.responsible_employee_id AS "ResponsibleEmployeeId", d.shipment_id AS "ShipmentId",
                d.actual_quantity AS "ActualQuantity", d.completed_by AS "CompletedBy", d.completed_on AS "CompletedOn",
                EXISTS (
                    SELECT 1 FROM sales.shipment s
                    JOIN inventory.stock_movement r ON r.reverses_movement_id = s.movement_id
                    WHERE s.shipment_id = d.shipment_id
                ) AS "IsReversed"
            FROM sales.shipment_document d WHERE d.order_id={orderId}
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
