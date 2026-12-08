namespace Erp.Shared.Contracts.Sales;

/// <summary>
/// How much of each sales order line production plans cover: the running total sales_order_line.planned_quantity.
/// Owner: gmgunel (Sales). Used by Manufacturing (MFG-8).
/// </summary>
public interface ISalesPlanning
{
    /// <summary>
    /// Adds <paramref name="quantity"/> to the order line's planned quantity, in SQL (backend-rules.md rule 3); a
    /// negative quantity takes some back, when a plan line is changed or cancelled. Locks the order line until the
    /// command ends. A 409 error if the total would go below zero or above the ordered quantity
    /// (planned_within_ordered); then nothing in the command is saved.
    /// </summary>
    Task AddPlannedQuantityAsync(int orderLineId, decimal quantity, CancellationToken cancellationToken);
}
