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
    /// so two commands that touch the same balances take turns instead of deadlocking. If any check fails, nothing
    /// in the command is saved.
    /// <list type="bullet">
    /// <item>409 insufficient_stock: a balance would go below zero (INV-4).</item>
    /// <item>409 stock_negative_on_date: a backdated movement would make a balance negative on some day since (INV-5).</item>
    /// <item>400 posting_date_in_future (CORE-7), 400 fractional_quantity (CORE-6), 400 quantity_too_precise (over 3 decimals).</item>
    /// <item>409 location_inactive, 400 quantity_must_be_positive, 400 reason_required (adjustments need a reason).</item>
    /// </list>
    /// Every movement except an adjustment must get its document row (shipment, receipt line, ...) in the same
    /// command: just before the command commits, a check fails it (500) if one has none (INV-2).
    /// Reversals go through <see cref="ReverseAsync"/>; passing one here is a programming error.
    /// </summary>
    Task<IReadOnlyList<int>> PostAsync(IReadOnlyList<StockMovementRequest> movements, CancellationToken cancellationToken);

    /// <summary>
    /// Takes a movement back with a reversal dated today: the same location, item and quantity, the other way
    /// (REVERSAL_OUT for stock that came in, REVERSAL_IN for stock that went out). Returns the reversal's id.
    /// Use it to correct your own documents; their running totals are yours to update.
    /// 404 movement_not_found, 409 movement_already_reversed, 409 reversal_cannot_be_reversed, 400 reason_required,
    /// 409 insufficient_stock, 409 location_inactive.
    /// </summary>
    Task<int> ReverseAsync(int movementId, string reason, CancellationToken cancellationToken);
}

/// <summary>One stock movement to post.</summary>
/// <param name="Type">What kind of movement it is. Its direction (in or out) follows from the type (INV-1).</param>
/// <param name="LocationId">The stock location. It must be active.</param>
/// <param name="ItemId">The item.</param>
/// <param name="Quantity">How much, always positive, and whole for items counted in pieces (CORE-6).</param>
/// <param name="MovedOn">The day the stock moved, the same as the document's (INV-3); not in the future (CORE-7).</param>
/// <param name="Reason">Why: required for adjustments.</param>
public sealed record StockMovementRequest(
    StockMovementType Type,
    int LocationId,
    int ItemId,
    decimal Quantity,
    DateOnly MovedOn,
    string? Reason = null);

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

    /// <summary>Out: takes back a movement that brought stock in. Posted only by ReverseAsync.</summary>
    ReversalOut,

    /// <summary>In: takes back a movement that took stock out. Posted only by ReverseAsync.</summary>
    ReversalIn,
}
