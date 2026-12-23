using Erp.Purchasing.Data;
using Erp.Purchasing.Errors;
using Erp.Shared.Contracts.Purchasing;
using Erp.Shared.Errors;
using Microsoft.EntityFrameworkCore;

namespace Erp.Purchasing.Features.Requisitions;

/// <summary>
/// MFG-23: P2M turns a production plan's material shortages into one purchase requisition. It's raised by the
/// production department (URT), HIGH priority and already SUBMITTED, so purchasing only has to approve it. Closing the
/// plan withdraws it again if purchasing hasn't.
/// Runs in the caller's command; errors roll the caller back.
/// </summary>
internal sealed class RequisitionService(PurchasingDbContext db, RequisitionHandlers handlers, TimeProvider time) : IRequisitionService
{
    /// <summary>The department production plans request from.</summary>
    internal const string ProductionDepartmentCode = "URT";

    public async Task<int> CreateForShortagesAsync(int productionPlanId, IReadOnlyList<ShortageLine> lines, DateOnly requiredBy, CancellationToken cancellationToken)
    {
        if (lines.Count == 0 || lines.Any(line => line.Quantity <= 0))
        {
            throw new ErpException(PurchasingErrors.QuantityInvalid);
        }
        var departmentId = await db.Departments.AsNoTracking()
            .Where(d => d.DepartmentCode == ProductionDepartmentCode)
            .Select(d => (int?)d.DepartmentId)
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new ErpException(PurchasingErrors.DepartmentNotFound, ProductionDepartmentCode);
        // A plan that is already late still needs its material as soon as possible.
        var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        var requisition = await handlers.CreateAsync(
            departmentId, productionPlanId, requiredBy < today ? today : requiredBy, "HIGH", "SUBMITTED",
            $"Material shortage for production plan {productionPlanId}",
            [.. lines.GroupBy(line => line.ItemId).Select(group => new RequisitionLineRequest(group.Key, group.Sum(line => line.Quantity)))],
            cancellationToken);
        return requisition.RequisitionId;
    }

    public async Task WithdrawForPlanAsync(int productionPlanId, string planNo, CancellationToken cancellationToken)
    {
        // The lock waits for an approval under way, and then leaves the requisition it approved alone.
        var waiting = await db.PurchaseRequisitions
            .FromSql($"""
                SELECT * FROM purchasing.purchase_requisition
                WHERE production_plan_id = {productionPlanId} AND status IN ('DRAFT', 'SUBMITTED')
                ORDER BY requisition_id FOR NO KEY UPDATE
                """)
            .ToListAsync(cancellationToken);
        foreach (var requisition in waiting)
        {
            requisition.Status = "CANCELLED";
            requisition.Notes = string.Join(". ", new[] { requisition.Notes, $"Withdrawn: production plan {planNo} was closed" }.Where(note => !string.IsNullOrEmpty(note)));
        }
        await db.SaveChangesAsync(cancellationToken);
    }
}
