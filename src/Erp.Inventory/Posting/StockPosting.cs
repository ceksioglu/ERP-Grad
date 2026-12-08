using Erp.Inventory.Data;
using Erp.Shared.Contracts.Inventory;
using Erp.Shared.Users;

namespace Erp.Inventory.Posting;

/// <summary>
/// The real <see cref="IStockPosting"/>. The database does the rest: the update_stock_balance trigger changes the
/// balance and refuses to let it go below zero (stock_not_negative, 409 insufficient_stock), and constraints check
/// quantities, reasons and reversals.
/// </summary>
internal sealed class StockPosting(InventoryDbContext inventory, ICurrentUser user) : IStockPosting
{
    /// <summary>Each movement type's code in inventory.movement_type.</summary>
    internal static readonly IReadOnlyDictionary<StockMovementType, string> Codes = new Dictionary<StockMovementType, string>
    {
        [StockMovementType.Receipt] = "RECEIPT",
        [StockMovementType.PurchaseReturn] = "PURCHASE_RETURN",
        [StockMovementType.SaleIssue] = "SALE_ISSUE",
        [StockMovementType.SaleReturn] = "SALE_RETURN",
        [StockMovementType.ProdIssue] = "PROD_ISSUE",
        [StockMovementType.ProdReturn] = "PROD_RETURN",
        [StockMovementType.ProdReceipt] = "PROD_RECEIPT",
        [StockMovementType.TransferOut] = "TRANSFER_OUT",
        [StockMovementType.TransferIn] = "TRANSFER_IN",
        [StockMovementType.AdjustmentOut] = "ADJUSTMENT_OUT",
        [StockMovementType.AdjustmentIn] = "ADJUSTMENT_IN",
        [StockMovementType.ReversalOut] = "REVERSAL_OUT",
        [StockMovementType.ReversalIn] = "REVERSAL_IN",
    };

    public async Task<IReadOnlyList<int>> PostAsync(IReadOnlyList<StockMovementRequest> movements, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(movements);
        var ids = new int[movements.Count];

        // Rule 5: everyone writes in the same order, so the trigger locks balances in the same order. One row per
        // save keeps that order; OrderBy is stable, so movements on one balance keep the caller's order.
        foreach (var (request, index) in movements.Select((request, index) => (request, index))
                     .OrderBy(pair => pair.request.LocationId)
                     .ThenBy(pair => pair.request.ItemId))
        {
            var movement = new StockMovement
            {
                MovementType = Codes[request.Type],
                LocationId = request.LocationId,
                ItemId = request.ItemId,
                Quantity = request.Quantity,
                MovedOn = request.MovedOn,
                RecordedBy = user.EmployeeId,
                Reason = request.Reason,
                ReversesMovementId = request.ReversesMovementId,
            };
            inventory.StockMovements.Add(movement);
            await inventory.SaveChangesAsync(cancellationToken);
            ids[index] = movement.MovementId;
        }
        return ids;
    }
}
