using System.ComponentModel.DataAnnotations;
using Erp.Inventory.Data;
using Erp.Inventory.Errors;
using Erp.Inventory.Posting;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Inventory;
using Erp.Shared.Errors;
using Erp.Shared.Rules;
using Microsoft.EntityFrameworkCore;

namespace Erp.Inventory.Features.Stock;

/// <param name="LocationId">Where the stock was counted.</param>
/// <param name="ItemId">The item counted.</param>
/// <param name="CountedQuantity">How much was found, in the item's unit.</param>
/// <param name="CountedOn">The day of the count; today if empty. Not in the future.</param>
/// <param name="Reason">Why the count was made, or why it differs.</param>
public sealed record StockCountRequest(
    [Required] int? LocationId,
    [Required] int? ItemId,
    [Required, Range(0d, 999_999_999d)] decimal? CountedQuantity,
    DateOnly? CountedOn,
    [Required, StringLength(500)] string? Reason);

/// <summary>What a stock count found, and the adjustment it posted (none when the count matched).</summary>
/// <param name="MovementId">The ADJUSTMENT_IN or ADJUSTMENT_OUT movement, or empty when nothing was posted.</param>
/// <param name="MovementType">ADJUSTMENT_IN (count surplus), ADJUSTMENT_OUT (count shortage), or empty.</param>
/// <param name="CountedOn">The day of the count.</param>
/// <param name="RecordedQuantity">The balance on that day before the count.</param>
/// <param name="CountedQuantity">What was found.</param>
/// <param name="Difference">Counted minus recorded: positive for a surplus.</param>
public sealed record StockCountResult(int? MovementId, string? MovementType, DateOnly CountedOn, decimal RecordedQuantity, decimal CountedQuantity, decimal Difference);

/// <summary>Records a stock count: posts the difference between the count and the balance on that day.</summary>
public sealed record CountStock(int LocationId, int ItemId, decimal CountedQuantity, DateOnly? CountedOn, string Reason) : ICommand<StockCountResult>;

internal sealed class CountStockHandler(InventoryDbContext inventory, IStockPosting stock, IPostingRules rules, TimeProvider time)
    : ICommandHandler<CountStock, StockCountResult>
{
    public async Task<StockCountResult> HandleAsync(CountStock command, CancellationToken cancellationToken)
    {
        var countedOn = command.CountedOn ?? DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        var counted = decimal.Round(command.CountedQuantity, 3, MidpointRounding.AwayFromZero); // quantities keep 3 decimals
        rules.EnsureNotInFuture(countedOn); // CORE-7
        await rules.EnsureWholeQuantitiesAsync([new ItemQuantity(command.ItemId, counted)], cancellationToken); // CORE-6

        // CORE-11. FOR KEY SHARE holds off a change to the item's serial flag (it locks the item FOR UPDATE) until the
        // adjustment below is saved, and from then on the item counts as used, so the flag stays as checked here.
        var item = (await inventory.Items
                       .FromSql($"SELECT * FROM core.item WHERE item_id = {command.ItemId} FOR KEY SHARE")
                       .AsNoTracking()
                       .ToListAsync(cancellationToken)).SingleOrDefault()
                   ?? throw new ErpException(InventoryErrors.UnknownItem);
        if (item.IsSerialized)
        {
            throw new ErpException(InventoryErrors.ItemHasSerialNumbers, item.ItemCode);
        }

        // Lock the location: every posting holds it shared (IStockPosting), so the balance read below stays true
        // until this command ends, and a second count of the same stock waits for this one.
        var location = await inventory.StockLocations
                           .FromSql($"SELECT * FROM inventory.stock_location WHERE location_id = {command.LocationId} FOR NO KEY UPDATE")
                           .AsNoTracking()
                           .SingleOrDefaultAsync(cancellationToken)
                       ?? throw new ErpException(InventoryErrors.UnknownLocation);
        if (!location.IsActive)
        {
            throw new ErpException(InventoryErrors.LocationInactive, location.LocationCode);
        }

        var recorded = await inventory.Database.SqlQuery<decimal>(
                $"""
                SELECT coalesce(sum(m.quantity * t.direction), 0) AS "Value"
                FROM inventory.stock_movement m JOIN inventory.movement_type t ON t.movement_type = m.movement_type
                WHERE m.location_id = {command.LocationId} AND m.item_id = {command.ItemId} AND m.moved_on <= {countedOn}
                """)
            .SingleAsync(cancellationToken);
        var difference = counted - recorded;
        if (difference == 0)
        {
            return new StockCountResult(null, null, countedOn, recorded, counted, 0);
        }

        var type = difference > 0 ? StockMovementType.AdjustmentIn : StockMovementType.AdjustmentOut;
        var ids = await stock.PostAsync(
            [new StockMovementRequest(type, command.LocationId, command.ItemId, Math.Abs(difference), countedOn, command.Reason)],
            cancellationToken);
        return new StockCountResult(ids[0], StockPosting.Codes[type], countedOn, recorded, counted, difference);
    }
}

/// <param name="Reason">Why the movement is taken back.</param>
public sealed record ReasonRequest([Required, StringLength(500)] string? Reason);

/// <summary>Takes back a stock count adjustment. Movements from documents are corrected through their document.</summary>
public sealed record ReverseAdjustment(int MovementId, string Reason) : ICreateCommand<MovementDetails>;

internal sealed class ReverseAdjustmentHandler(InventoryDbContext inventory, IStockPosting stock, StockQueries queries)
    : ICommandHandler<ReverseAdjustment, MovementDetails>
{
    public async Task<MovementDetails> HandleAsync(ReverseAdjustment command, CancellationToken cancellationToken)
    {
        var movement = await inventory.StockMovements.Where(movement => movement.MovementId == command.MovementId)
                           .Select(movement => new { movement.MovementType, movement.Item.ItemCode, movement.Item.IsSerialized })
                           .SingleOrDefaultAsync(cancellationToken)
                       ?? throw new ErpException(InventoryErrors.MovementNotFound, command.MovementId);
        if (movement.MovementType is not ("ADJUSTMENT_IN" or "ADJUSTMENT_OUT"))
        {
            throw new ErpException(InventoryErrors.NotAnAdjustment, command.MovementId);
        }
        // CORE-11. The item has this movement, so its serial flag can't change any more.
        if (movement.IsSerialized)
        {
            throw new ErpException(InventoryErrors.ItemHasSerialNumbers, movement.ItemCode);
        }
        var reversal = await stock.ReverseAsync(command.MovementId, command.Reason, cancellationToken);
        return await queries.MovementAsync(reversal, cancellationToken);
    }
}
