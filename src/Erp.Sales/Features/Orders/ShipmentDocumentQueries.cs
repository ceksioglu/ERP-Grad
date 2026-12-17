using Erp.Sales.Data;
using Erp.Sales.Errors;
using Erp.Shared.Errors;
using Microsoft.EntityFrameworkCore;

namespace Erp.Sales.Features.Orders;

public sealed class ShipmentDocumentQueries(SalesDbContext db)
{
    public async Task<ShipmentDocumentView> GetAsync(int orderId, int documentId, CancellationToken ct) =>
        await db.Database.SqlQuery<ShipmentDocumentView>($"""
            SELECT document_id AS "DocumentId", order_id AS "OrderId", order_line_id AS "OrderLineId",
                location_id AS "LocationId", prepared_quantity AS "PreparedQuantity", created_by AS "CreatedBy",
                responsible_employee_id AS "ResponsibleEmployeeId", shipment_id AS "ShipmentId",
                actual_quantity AS "ActualQuantity", completed_by AS "CompletedBy", completed_on AS "CompletedOn"
            FROM sales.shipment_document WHERE document_id={documentId} AND order_id={orderId}
            """).SingleOrDefaultAsync(ct) ?? throw new ErpException(SalesErrors.ShipmentDocumentNotFound);
}
