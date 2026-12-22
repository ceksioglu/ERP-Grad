using System.ComponentModel.DataAnnotations;
using Erp.Inventory.Data;
using Erp.Inventory.Errors;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Inventory;
using Erp.Shared.Contracts.Manufacturing;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Microsoft.EntityFrameworkCore;

namespace Erp.Inventory.Features.Transfers;

/// <param name="ItemId">The item to move.</param>
/// <param name="FromLocationId">Where it leaves.</param>
/// <param name="ToLocationId">Where it arrives.</param>
/// <param name="Quantity">How much, in the item's unit.</param>
/// <param name="MovedOn">The day it moved; today if empty. Not in the future.</param>
/// <param name="Note">Anything worth knowing, kept on both movements.</param>
/// <param name="SerialNumbers">For a serial-numbered item, the serial number of each unit that moves (INV-9); none otherwise.</param>
public sealed record TransferRequest(
    [Required] int? ItemId,
    [Required] int? FromLocationId,
    [Required] int? ToLocationId,
    [Required, Range(0.001, 999_999_999)] decimal? Quantity,
    DateOnly? MovedOn,
    [StringLength(500)] string? Note,
    IReadOnlyList<string>? SerialNumbers = null);

/// <summary>A transfer of stock between two locations: one TRANSFER_OUT and one TRANSFER_IN movement (INV-8).</summary>
/// <param name="TransferId">The transfer's id.</param>
/// <param name="ItemId">The item's id.</param>
/// <param name="ItemCode">The item's code.</param>
/// <param name="ItemName">The item's name.</param>
/// <param name="Quantity">How much moved.</param>
/// <param name="FromLocationId">Where it left.</param>
/// <param name="FromLocationCode">That location's code.</param>
/// <param name="ToLocationId">Where it arrived.</param>
/// <param name="ToLocationCode">That location's code.</param>
/// <param name="MovedOn">The day it moved.</param>
/// <param name="OutMovementId">The TRANSFER_OUT movement.</param>
/// <param name="InMovementId">The TRANSFER_IN movement.</param>
/// <param name="Reversed">True once the transfer has been taken back.</param>
public sealed record TransferDetails(
    int TransferId, int ItemId, string ItemCode, string ItemName, decimal Quantity,
    int FromLocationId, string FromLocationCode, int ToLocationId, string ToLocationCode,
    DateOnly MovedOn, int OutMovementId, int InMovementId, bool Reversed);

public sealed record TransferStock(int ItemId, int FromLocationId, int ToLocationId, decimal Quantity, DateOnly? MovedOn, string? Note, IReadOnlyList<string> SerialNumbers)
    : ICreateCommand<TransferDetails>;

/// <summary>Takes a whole transfer back: both of its movements, each with a reversal dated today.</summary>
public sealed record ReverseTransfer(int TransferId, string Reason) : ICommand<TransferDetails>;

internal sealed class TransferStockHandler(InventoryDbContext inventory, IStockPosting stock, IItemUnits units, TransferQueries queries, TimeProvider time)
    : ICommandHandler<TransferStock, TransferDetails>
{
    public async Task<TransferDetails> HandleAsync(TransferStock command, CancellationToken cancellationToken)
    {
        if (command.FromLocationId == command.ToLocationId)
        {
            throw new ErpException(InventoryErrors.TransferSameLocation);
        }
        var movedOn = command.MovedOn ?? DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        var ids = await stock.PostAsync(
            [
                new StockMovementRequest(StockMovementType.TransferOut, command.FromLocationId, command.ItemId, command.Quantity, movedOn, command.Note),
                new StockMovementRequest(StockMovementType.TransferIn, command.ToLocationId, command.ItemId, command.Quantity, movedOn, command.Note),
            ],
            cancellationToken);
        var transfer = new StockTransfer
        {
            ItemId = command.ItemId,
            Quantity = command.Quantity,
            FromLocationId = command.FromLocationId,
            ToLocationId = command.ToLocationId,
            OutMovementId = ids[0],
            InMovementId = ids[1],
        };
        inventory.StockTransfers.Add(transfer);
        await inventory.SaveChangesAsync(cancellationToken);
        await units.MoveAsync(transfer.TransferId, command.SerialNumbers, cancellationToken); // INV-9
        return await queries.GetAsync(transfer.TransferId, cancellationToken);
    }
}

internal sealed class ReverseTransferHandler(InventoryDbContext inventory, IStockPosting stock, IItemUnits units, TransferQueries queries)
    : ICommandHandler<ReverseTransfer, TransferDetails>
{
    public async Task<TransferDetails> HandleAsync(ReverseTransfer command, CancellationToken cancellationToken)
    {
        // A row lock, not a change: stock_transfer rows are final.
        var transfer = (await inventory.StockTransfers
                           .FromSql($"SELECT * FROM inventory.stock_transfer WHERE transfer_id = {command.TransferId} FOR UPDATE")
                           .AsNoTracking()
                           .ToListAsync(cancellationToken)).SingleOrDefault()
                       ?? throw new ErpException(InventoryErrors.TransferNotFound, command.TransferId);

        // Rule 5: by location. A second reversal fails on the first movement with 409 movement_already_reversed.
        foreach (var (movementId, _) in new[] { (transfer.OutMovementId, transfer.FromLocationId), (transfer.InMovementId, transfer.ToLocationId) }
                     .OrderBy(movement => movement.Item2))
        {
            await stock.ReverseAsync(movementId, command.Reason, cancellationToken);
        }
        await units.UndoMoveAsync(transfer.TransferId, cancellationToken); // INV-9: the same units go back
        return await queries.GetAsync(transfer.TransferId, cancellationToken);
    }
}

/// <summary>Reads stock transfers.</summary>
public sealed class TransferQueries(InventoryDbContext inventory)
{
    /// <summary>Transfers, newest first, optionally for one item or touching one location.</summary>
    public Task<Paged<TransferDetails>> ListAsync(int? itemId, int? locationId, PageRequest paging, CancellationToken cancellationToken) =>
        Project(inventory.StockTransfers
                .Where(transfer => (itemId == null || transfer.ItemId == itemId)
                                   && (locationId == null || transfer.FromLocationId == locationId || transfer.ToLocationId == locationId))
                .OrderByDescending(transfer => transfer.TransferId))
            .ToPageAsync(paging, cancellationToken);

    /// <summary>One transfer, or 404 transfer_not_found.</summary>
    public async Task<TransferDetails> GetAsync(int transferId, CancellationToken cancellationToken) =>
        await Project(inventory.StockTransfers.Where(transfer => transfer.TransferId == transferId)).SingleOrDefaultAsync(cancellationToken)
        ?? throw new ErpException(InventoryErrors.TransferNotFound, transferId);

    // Filter and sort before this: EF can't translate a condition on a record it built.
    private IQueryable<TransferDetails> Project(IQueryable<StockTransfer> transfers) =>
        from transfer in transfers.AsNoTracking()
        join item in inventory.Items on transfer.ItemId equals item.ItemId
        join source in inventory.StockLocations on transfer.FromLocationId equals source.LocationId
        join target in inventory.StockLocations on transfer.ToLocationId equals target.LocationId
        join leaving in inventory.StockMovements on transfer.OutMovementId equals leaving.MovementId
        select new TransferDetails(
            transfer.TransferId, item.ItemId, item.ItemCode, item.ItemName, transfer.Quantity,
            source.LocationId, source.LocationCode, target.LocationId, target.LocationCode,
            leaving.MovedOn, transfer.OutMovementId, transfer.InMovementId,
            inventory.StockMovements.Any(reversal => reversal.ReversesMovementId == transfer.OutMovementId));
}
