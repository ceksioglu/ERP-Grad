using Microsoft.EntityFrameworkCore;

namespace Erp.Manufacturing.Data;

/// <summary>Hand-written additions to the generated context in Generated/.</summary>
public partial class ManufacturingDbContext
{
    partial void OnModelCreatingPartial(ModelBuilder modelBuilder)
    {
        // P2M only reads inventory.stock_movement (for the day a movement was posted), but EF still has to build its model.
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
        // The scaffolder marks direction required because that key used it, but reversals have none.
        movement.Property(m => m.Direction).IsRequired(false);
    }
}
