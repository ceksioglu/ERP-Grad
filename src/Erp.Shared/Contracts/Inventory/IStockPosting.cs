namespace Erp.Shared.Contracts.Inventory;

/// <summary>
/// The only way to change stock (INV-1 to INV-8). Owner: ceksioglu (Inventory). Used by every cycle.
/// The movements are part of the caller's command: they commit or roll back with its document.
/// </summary>
public interface IStockPosting
{
    /// <summary>
    /// Posts the movements, recorded by the signed-in employee, and returns their new ids in the order given, for
    /// the document rows that point at them. They're written sorted by location, then item (backend-rules.md rule 5),
    /// so two commands that touch the same balances take turns instead of deadlocking.
    /// 409 insufficient_stock if a balance would go below zero; then nothing in the command is saved.
    /// 400 quantity_must_be_positive, 400 reason_required (adjustments and reversals need a reason),
    /// 409 movement_already_reversed.
    /// </summary>
    /// <remarks>
    /// A reversal names the movement it takes back and repeats its location, item and quantity; the database refuses
    /// one that doesn't match. Not checked yet, coming with the Inventory endpoints: backdated movements that would
    /// make stock negative on an earlier date (INV-5), dates in the future (CORE-7), and fractions of an item
    /// counted in pieces (CORE-6).
    /// </remarks>
    Task<IReadOnlyList<int>> PostAsync(IReadOnlyList<StockMovementRequest> movements, CancellationToken cancellationToken);
}

/// <summary>One stock movement to post.</summary>
/// <param name="Type">What kind of movement it is. Its direction (in or out) follows from the type (INV-1).</param>
/// <param name="LocationId">The stock location.</param>
/// <param name="ItemId">The item.</param>
/// <param name="Quantity">How much, always positive.</param>
/// <param name="MovedOn">The day the stock moved, the same as the document's (INV-3).</param>
/// <param name="Reason">Why: required for adjustments and reversals.</param>
/// <param name="ReversesMovementId">For a reversal only: the movement it takes back.</param>
public sealed record StockMovementRequest(
    StockMovementType Type,
    int LocationId,
    int ItemId,
    decimal Quantity,
    DateOnly MovedOn,
    string? Reason = null,
    int? ReversesMovementId = null);

/// <summary>The movement types in inventory.movement_type. Each document posts its own type (INV-3, INV-8).</summary>
public enum StockMovementType
{
    /// <summary>In: a goods receipt from a supplier.</summary>
    Receipt,

    /// <summary>Out: goods sent back to a supplier.</summary>
    PurchaseReturn,

    /// <summary>Out: a shipment to a customer.</summary>
    SaleIssue,

    /// <summary>In: goods a customer sent back.</summary>
    SaleReturn,

    /// <summary>Out: material issued to a production order.</summary>
    ProdIssue,

    /// <summary>In: unused material returned from a production order.</summary>
    ProdReturn,

    /// <summary>In: finished goods received from a production order.</summary>
    ProdReceipt,

    /// <summary>Out: the leaving half of a transfer between locations.</summary>
    TransferOut,

    /// <summary>In: the arriving half of a transfer between locations.</summary>
    TransferIn,

    /// <summary>Out: a stock count found less than recorded. Needs a reason.</summary>
    AdjustmentOut,

    /// <summary>In: a stock count found more than recorded. Needs a reason.</summary>
    AdjustmentIn,

    /// <summary>Out: takes back a movement that brought stock in. Needs a reason and the movement it reverses.</summary>
    ReversalOut,

    /// <summary>In: takes back a movement that took stock out. Needs a reason and the movement it reverses.</summary>
    ReversalIn,
}
