using Erp.Purchasing.Data;
using Erp.Purchasing.Errors;
using Erp.Shared.Errors;
using Microsoft.EntityFrameworkCore;

namespace Erp.Purchasing.Features.Common;

/// <summary>
/// Checks on the shared master data that purchasing documents point at. Each check locks the row FOR SHARE first, so
/// an item or supplier can't be deactivated between the check and the commit (backend-rules.md rule 2).
/// </summary>
internal static class MasterData
{
    /// <summary>CORE-3: new orders refuse an inactive supplier. Returns the supplier's default payment terms.</summary>
    public static async Task<Supplier> ActiveSupplierAsync(this PurchasingDbContext db, int supplierId, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM core.supplier WHERE supplier_id = {supplierId} FOR SHARE", cancellationToken);
        var supplier = await db.Suppliers.AsNoTracking().SingleOrDefaultAsync(s => s.SupplierId == supplierId, cancellationToken)
            ?? throw new ErpException(PurchasingErrors.SupplierNotFound, supplierId);
        if (!supplier.IsActive)
        {
            throw new ErpException(PurchasingErrors.SupplierInactive, supplier.SupplierCode);
        }
        return supplier;
    }

    /// <summary>PUR-1: requested, ordered and received items are active and purchasable. Locks them in id order.</summary>
    public static async Task EnsurePurchasableAsync(this PurchasingDbContext db, IEnumerable<int> itemIds, CancellationToken cancellationToken)
    {
        foreach (var itemId in itemIds.Distinct().Order())
        {
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM core.item WHERE item_id = {itemId} FOR SHARE", cancellationToken);
            var item = await db.Items.AsNoTracking().Where(i => i.ItemId == itemId)
                .Select(i => new { i.ItemCode, i.IsActive, i.IsPurchasable })
                .SingleOrDefaultAsync(cancellationToken)
                ?? throw new ErpException(PurchasingErrors.ItemNotFound, itemId);
            if (!item.IsActive)
            {
                throw new ErpException(PurchasingErrors.ItemInactive, item.ItemCode);
            }
            if (!item.IsPurchasable)
            {
                throw new ErpException(PurchasingErrors.ItemNotPurchasable, item.ItemCode);
            }
        }
    }

    /// <summary>A requisition's department must exist and be active.</summary>
    public static async Task EnsureActiveDepartmentAsync(this PurchasingDbContext db, int departmentId, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM core.department WHERE department_id = {departmentId} FOR SHARE", cancellationToken);
        var department = await db.Departments.AsNoTracking().SingleOrDefaultAsync(d => d.DepartmentId == departmentId, cancellationToken)
            ?? throw new ErpException(PurchasingErrors.DepartmentNotFound, departmentId);
        if (!department.IsActive)
        {
            throw new ErpException(PurchasingErrors.DepartmentInactive, department.DepartmentCode);
        }
    }
}
