using Microsoft.EntityFrameworkCore;

namespace Erp.Inventory.Data;

/// <summary>Hand-written additions to the generated context in Generated/.</summary>
public partial class InventoryDbContext
{
    partial void OnModelCreatingPartial(ModelBuilder modelBuilder)
    {
        // reversal_matches_original points a reversal at (movement_id, location_id, item_id, quantity, direction).
        // direction is a generated column, and empty on reversals, so EF can't use that unique constraint as a key
        // and refuses to build the model. The database enforces the rule; code only needs ReversesMovementId.
        var movement = modelBuilder.Entity<StockMovement>();
        var type = movement.Metadata;
        foreach (var reversal in type.GetForeignKeys().Where(key => key.Properties.Any(p => p.Name == nameof(StockMovement.ReversesMovementId))).ToList())
        {
            type.RemoveForeignKey(reversal); // removes its two navigations too
        }
        foreach (var key in type.GetKeys().Where(key => key.Properties.Any(p => p.Name == nameof(StockMovement.Direction))).ToList())
        {
            type.RemoveKey(key);
        }
        // Keep EF from mapping the now unused navigation properties again by convention.
        movement.Ignore(m => m.StockMovementNavigation);
        movement.Ignore(m => m.InverseStockMovementNavigation);
        // The scaffolder marks direction required because that key used it. Reversals have none, and reading one
        // back after an insert would fail.
        movement.Property(m => m.Direction).IsRequired(false);
    }
}
