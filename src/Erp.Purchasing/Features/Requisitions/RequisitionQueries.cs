using Erp.Purchasing.Data;
using Erp.Purchasing.Errors;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Microsoft.EntityFrameworkCore;

namespace Erp.Purchasing.Features.Requisitions;

/// <summary>Reads purchase requisitions.</summary>
public sealed class RequisitionQueries(PurchasingDbContext db)
{
    public async Task<RequisitionDetails> GetAsync(int id, CancellationToken cancellationToken)
    {
        var requisition = await db.PurchaseRequisitions.AsNoTracking()
            .SingleOrDefaultAsync(r => r.RequisitionId == id, cancellationToken)
            ?? throw new ErpException(PurchasingErrors.RequisitionNotFound, id);
        var lines = await db.PurchaseRequisitionLines.AsNoTracking()
            .Where(l => l.RequisitionId == id)
            .OrderBy(l => l.LineNo)
            .Select(l => new RequisitionLineDetails(
                l.RequisitionLineId, l.LineNo, l.ItemId, l.Item.ItemCode, l.Item.ItemName, l.Quantity, l.EstimatedUnitCost,
                l.PurchaseOrderLines.Where(o => o.Order.Status != "CANCELLED").Select(o => (int?)o.OrderId).FirstOrDefault(),
                l.PurchaseOrderLines.Where(o => o.Order.Status != "CANCELLED").Select(o => o.Order.OrderNo).FirstOrDefault()))
            .ToListAsync(cancellationToken);
        return new RequisitionDetails(
            requisition.RequisitionId, requisition.RequisitionNo, requisition.DepartmentId, requisition.ProductionPlanId,
            requisition.RequestedBy, requisition.RequestedOn, requisition.RequiredBy, requisition.Priority, requisition.Status,
            requisition.ApprovedBy, requisition.Notes, lines);
    }

    public Task<Paged<RequisitionSummary>> ListAsync(string? status, int? productionPlanId, PageRequest paging, CancellationToken cancellationToken) =>
        db.PurchaseRequisitions.AsNoTracking()
            .Where(r => status == null || r.Status == status)
            .Where(r => productionPlanId == null || r.ProductionPlanId == productionPlanId)
            .OrderByDescending(r => r.RequisitionId)
            .Select(r => new RequisitionSummary(r.RequisitionId, r.RequisitionNo, r.DepartmentId, r.RequestedOn, r.RequiredBy, r.Priority, r.Status))
            .ToPageAsync(paging, cancellationToken);
}
