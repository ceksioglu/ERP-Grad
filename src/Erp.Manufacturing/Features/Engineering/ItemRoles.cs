using Erp.Manufacturing.Data;
using Erp.Manufacturing.Errors;
using Erp.Shared.Errors;
using Microsoft.EntityFrameworkCore;

namespace Erp.Manufacturing.Features.Engineering;

/// <summary>
/// MFG-1: BOMs and routings are for active, manufacturable items, and components are active, consumable items.
/// Each check locks the item FOR SHARE first, so it can't be retired or lose its role before the command commits
/// (backend-rules.md rule 2).
/// </summary>
internal static class ItemRoles
{
    /// <summary>The item a BOM or routing is for. 400 unknown_item, 409 item_inactive or item_not_manufacturable.</summary>
    public static async Task<Item> ManufacturableItemAsync(this ManufacturingDbContext db, int itemId, CancellationToken cancellationToken)
    {
        var item = await db.ActiveItemAsync(itemId, cancellationToken);
        return item.IsManufacturable ? item : throw new ErpException(ManufacturingErrors.ItemNotManufacturable, item.ItemCode);
    }

    /// <summary>A component of a BOM. 400 unknown_item, 409 item_inactive, component_not_consumable or component_has_serial_numbers.</summary>
    public static async Task<Item> ComponentAsync(this ManufacturingDbContext db, int itemId, CancellationToken cancellationToken)
    {
        var item = await db.ActiveItemAsync(itemId, cancellationToken);
        return !item.IsConsumable ? throw new ErpException(ManufacturingErrors.ComponentNotConsumable, item.ItemCode)
            : item.IsSerialized ? throw new ErpException(ManufacturingErrors.ComponentHasSerialNumbers, item.ItemCode)
            : item;
    }

    private static async Task<Item> ActiveItemAsync(this ManufacturingDbContext db, int itemId, CancellationToken cancellationToken)
    {
        var item = (await db.Items.FromSql($"SELECT * FROM core.item WHERE item_id = {itemId} FOR SHARE")
                .AsNoTracking()
                .ToListAsync(cancellationToken)).SingleOrDefault()
            ?? throw new ErpException(ManufacturingErrors.UnknownItem, itemId);
        return item.IsActive ? item : throw new ErpException(ManufacturingErrors.ItemInactive, item.ItemCode);
    }
}
