using System.ComponentModel.DataAnnotations;
using Erp.Manufacturing.Data;
using Erp.Manufacturing.Errors;
using Erp.Manufacturing.Features.Engineering;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Manufacturing;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Microsoft.EntityFrameworkCore;

namespace Erp.Manufacturing.Features.Orders;

/// <summary>A unit of a serial-numbered item.</summary>
/// <param name="ItemUnitId">The unit's id.</param>
/// <param name="ItemId">Its item.</param>
/// <param name="ItemCode">That item's code.</param>
/// <param name="SerialNumber">Its serial number, unique for the item.</param>
/// <param name="Status">IN_STOCK, SHIPPED or SCRAPPED.</param>
/// <param name="StatusLabel">The status, in the caller's language.</param>
/// <param name="ProductionOrderId">The production order that made it.</param>
/// <param name="OrderNo">That order's number.</param>
/// <param name="ShipmentId">The shipment it left with, while the customer has it.</param>
/// <param name="ProductionReceiptId">The receipt it came into stock with. Empty when that wasn't recorded.</param>
/// <param name="LocationId">Where it is, while it's in stock. Empty for a unit in stock when nobody has recorded where it is.</param>
/// <param name="LocationCode">That location's code.</param>
/// <param name="LocatedSince">The day it got there, or the day its location was recorded.</param>
public sealed record ItemUnitDetails(
    int ItemUnitId, int ItemId, string ItemCode, string SerialNumber, string Status, string StatusLabel, int ProductionOrderId, string OrderNo, int? ShipmentId,
    int? ProductionReceiptId, int? LocationId, string? LocationCode, DateOnly? LocatedSince);

/// <param name="LocationId">Where the unit is.</param>
public sealed record UnitLocationRequest([Required] int? LocationId);

/// <summary>Records where a unit in stock is, when that isn't known (INV-9). A known location changes only through a transfer.</summary>
public sealed record RecordUnitLocation(int ItemUnitId, int LocationId) : ICommand<ItemUnitDetails>;

/// <summary>Statuses of units.</summary>
internal static class ItemUnitStatus
{
    public const string InStock = "IN_STOCK";
    public const string Shipped = "SHIPPED";

    public static string Label(string status) => Erp.Shared.Resources.Labels.Get("item_unit_status", status);
}

/// <summary>
/// The real <see cref="IItemUnits"/>. Callers post the stock first, which locks its balances; the units are locked after
/// that, in id order, so commands that need the same units take turns instead of deadlocking.
/// </summary>
internal sealed class ItemUnitRegistry(ManufacturingDbContext db, TimeProvider time) : IItemUnits
{
    // Reversals are dated today, so what they put back is there from today.
    private DateOnly Today => DateOnly.FromDateTime(time.GetLocalNow().DateTime);

    public async Task MarkShippedAsync(int shipmentId, int itemId, IReadOnlyList<string> serialNumbers, CancellationToken cancellationToken)
    {
        var shipment = await db.Shipments.AsNoTracking()
                           .Where(row => row.ShipmentId == shipmentId && row.ItemId == itemId)
                           .Select(row => new { row.LocationId, row.Quantity, row.StockMovement.MovedOn })
                           .SingleOrDefaultAsync(cancellationToken)
                       ?? throw NotSaved($"Shipment {shipmentId} of item {itemId}");
        foreach (var unit in await TakeAsync(itemId, shipment.LocationId, shipment.Quantity, shipment.MovedOn, serialNumbers, cancellationToken))
        {
            unit.Status = ItemUnitStatus.Shipped;
            unit.ShipmentId = shipmentId;
            unit.LocationId = null;
            unit.LocatedSince = null;
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task UndoShipmentAsync(int shipmentId, CancellationToken cancellationToken)
    {
        var shipment = await db.Shipments.AsNoTracking().SingleOrDefaultAsync(row => row.ShipmentId == shipmentId, cancellationToken)
                       ?? throw NotSaved($"Shipment {shipmentId}");
        if (!await IsSerializedAsync(shipment.ItemId, cancellationToken))
        {
            return;
        }
        var units = await db.ItemUnits
            .FromSql($"SELECT * FROM production.item_unit WHERE shipment_id = {shipmentId} ORDER BY item_unit_id FOR NO KEY UPDATE")
            .ToListAsync(cancellationToken);
        EnsureAllRecorded(units.Count, shipment.Quantity);
        foreach (var unit in units)
        {
            unit.Status = ItemUnitStatus.InStock;
            unit.ShipmentId = null;
            Place(unit, shipment.LocationId, Today);
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task MarkReturnedAsync(int returnId, IReadOnlyList<string> serialNumbers, CancellationToken cancellationToken)
    {
        var back = await db.SalesReturns.AsNoTracking()
                       .Where(row => row.ReturnId == returnId)
                       .Select(row => new { row.ItemId, row.OrderLineId, row.LocationId, row.Quantity, row.StockMovement.MovedOn })
                       .SingleOrDefaultAsync(cancellationToken)
                   ?? throw NotSaved($"Return {returnId}");
        foreach (var (serial, unit) in await NamedAsync(back.ItemId, back.Quantity, serialNumbers, cancellationToken))
        {
            var shipment = await db.Shipments.AsNoTracking()
                .Where(row => unit != null && row.ShipmentId == unit.ShipmentId && row.OrderLineId == back.OrderLineId)
                .Select(row => new { row.ShipmentId, row.StockMovement.MovedOn })
                .SingleOrDefaultAsync(cancellationToken);
            if (unit is null || shipment is null)
            {
                throw new ErpException(ManufacturingErrors.ItemUnitNotWithCustomer, serial);
            }
            if (shipment.MovedOn > back.MovedOn)
            {
                throw new ErpException(ManufacturingErrors.ItemUnitShippedLater, serial, Quantities.Day(shipment.MovedOn));
            }
            db.ItemUnitReturns.Add(new ItemUnitReturn { ReturnId = returnId, ItemUnitId = unit.ItemUnitId, ItemId = unit.ItemId, ShipmentId = shipment.ShipmentId });
            unit.Status = ItemUnitStatus.InStock;
            unit.ShipmentId = null;
            Place(unit, back.LocationId, back.MovedOn);
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task MoveAsync(int transferId, IReadOnlyList<string> serialNumbers, CancellationToken cancellationToken)
    {
        var transfer = await TransferAsync(transferId, cancellationToken);
        var movedOn = await db.StockMovements.Where(row => row.MovementId == transfer.OutMovementId).Select(row => row.MovedOn).SingleAsync(cancellationToken);
        foreach (var unit in await TakeAsync(transfer.ItemId, transfer.FromLocationId, transfer.Quantity, movedOn, serialNumbers, cancellationToken))
        {
            Place(unit, transfer.ToLocationId, movedOn);
            db.ItemUnitTransfers.Add(new ItemUnitTransfer { TransferId = transferId, ItemUnitId = unit.ItemUnitId, ItemId = unit.ItemId });
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task UndoMoveAsync(int transferId, CancellationToken cancellationToken)
    {
        var transfer = await TransferAsync(transferId, cancellationToken);
        if (!await IsSerializedAsync(transfer.ItemId, cancellationToken))
        {
            return;
        }
        var units = await db.ItemUnits
            .FromSql($"""
                SELECT * FROM production.item_unit
                WHERE item_unit_id IN (SELECT item_unit_id FROM production.item_unit_transfer WHERE transfer_id = {transferId})
                ORDER BY item_unit_id FOR NO KEY UPDATE
                """)
            .ToListAsync(cancellationToken);
        EnsureAllRecorded(units.Count, transfer.Quantity);
        foreach (var unit in units)
        {
            await EnsureAtAsync(unit, transfer.ToLocationId, cancellationToken);
            Place(unit, transfer.FromLocationId, Today);
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// The units with these serial numbers, locked, after checking that there's one for each unit that moves and that each
    /// was in stock at the location by that day. Empty for an item without serial numbers.
    /// </summary>
    private async Task<IReadOnlyList<ItemUnit>> TakeAsync(
        int itemId, int locationId, decimal quantity, DateOnly day, IReadOnlyList<string> serialNumbers, CancellationToken cancellationToken)
    {
        var units = new List<ItemUnit>();
        foreach (var (serial, named) in await NamedAsync(itemId, quantity, serialNumbers, cancellationToken))
        {
            var unit = named ?? throw new ErpException(ManufacturingErrors.ItemUnitNotInStock, serial);
            await EnsureAtAsync(unit, locationId, cancellationToken);
            if (unit.LocatedSince is { } since && since > day)
            {
                throw new ErpException(ManufacturingErrors.ItemUnitNotThereYet, serial, Quantities.Day(since));
            }
            units.Add(unit);
        }
        return units;
    }

    /// <summary>
    /// The item's units with these serial numbers, locked, after checking that there's one for each unit of the quantity.
    /// A serial number the item doesn't have comes without a unit. Empty for an item without serial numbers.
    /// </summary>
    private async Task<IReadOnlyList<(string Serial, ItemUnit? Unit)>> NamedAsync(
        int itemId, decimal quantity, IReadOnlyList<string> serialNumbers, CancellationToken cancellationToken)
    {
        var item = await db.Items.AsNoTracking().SingleAsync(row => row.ItemId == itemId, cancellationToken);
        var serials = SerialNumbers.Trimmed(serialNumbers).ToArray(); // as receipts stored them, so " S-1 " finds S-1
        SerialNumbers.EnsureOnePerUnit(item, quantity, serials);
        if (serials.Length == 0)
        {
            return [];
        }
        var units = await db.ItemUnits
            .FromSql($"SELECT * FROM production.item_unit WHERE item_id = {itemId} AND serial_number = ANY({serials}) ORDER BY item_unit_id FOR NO KEY UPDATE")
            .ToListAsync(cancellationToken);
        return [.. serials.Select(serial => (serial, units.SingleOrDefault(unit => unit.SerialNumber == serial)))];
    }

    private async Task EnsureAtAsync(ItemUnit unit, int locationId, CancellationToken cancellationToken)
    {
        if (unit.Status != ItemUnitStatus.InStock)
        {
            throw new ErpException(ManufacturingErrors.ItemUnitNotInStock, unit.SerialNumber);
        }
        if (unit.LocationId is null)
        {
            throw new ErpException(ManufacturingErrors.ItemUnitLocationUnknown, unit.SerialNumber);
        }
        if (unit.LocationId != locationId)
        {
            var code = await db.StockLocations.Where(row => row.LocationId == unit.LocationId).Select(row => row.LocationCode).SingleAsync(cancellationToken);
            throw new ErpException(ManufacturingErrors.ItemUnitElsewhere, unit.SerialNumber, code);
        }
    }

    private static void Place(ItemUnit unit, int locationId, DateOnly since)
    {
        unit.LocationId = locationId;
        unit.LocatedSince = since;
    }

    /// <summary>Which units a shipment or transfer from before INV-9 moved may not be known, and isn't guessed.</summary>
    private static void EnsureAllRecorded(int units, decimal quantity)
    {
        if (units != quantity)
        {
            throw new ErpException(ManufacturingErrors.SerialNumbersNotRecorded);
        }
    }

    private Task<bool> IsSerializedAsync(int itemId, CancellationToken cancellationToken) =>
        db.Items.Where(row => row.ItemId == itemId).Select(row => row.IsSerialized).SingleAsync(cancellationToken);

    private async Task<StockTransfer> TransferAsync(int transferId, CancellationToken cancellationToken) =>
        await db.StockTransfers.AsNoTracking().SingleOrDefaultAsync(row => row.TransferId == transferId, cancellationToken)
        ?? throw NotSaved($"Transfer {transferId}");

    private static InvalidOperationException NotSaved(string document) =>
        new($"{document} isn't in the database. Save it before calling IItemUnits, in the same command.");
}

/// <summary>Records a unit's location. It locks the stock balance before the unit, the same order as posting stock.</summary>
internal sealed class ItemUnitHandlers(ManufacturingDbContext db, ItemUnitQueries queries, TimeProvider time) : ICommandHandler<RecordUnitLocation, ItemUnitDetails>
{
    public async Task<ItemUnitDetails> HandleAsync(RecordUnitLocation command, CancellationToken cancellationToken)
    {
        var item = await db.ItemUnits.Where(row => row.ItemUnitId == command.ItemUnitId)
                       .Select(row => new { row.ItemId, row.ProductionOrder.Item.ItemCode })
                       .SingleOrDefaultAsync(cancellationToken)
                   ?? throw new ErpException(ManufacturingErrors.ItemUnitNotFound, command.ItemUnitId);
        var location = await db.StockLocations.AsNoTracking().SingleOrDefaultAsync(row => row.LocationId == command.LocationId, cancellationToken)
                       ?? throw new ErpException(ManufacturingErrors.UnknownLocation, command.LocationId);
        var balance = (await db.StockBalances
            .FromSql($"SELECT * FROM inventory.stock_balance WHERE location_id = {command.LocationId} AND item_id = {item.ItemId} FOR NO KEY UPDATE")
            .AsNoTracking()
            .ToListAsync(cancellationToken)).SingleOrDefault();
        var unit = (await db.ItemUnits
            .FromSql($"SELECT * FROM production.item_unit WHERE item_unit_id = {command.ItemUnitId} FOR NO KEY UPDATE")
            .ToListAsync(cancellationToken)).Single();

        if (unit.Status != ItemUnitStatus.InStock)
        {
            throw new ErpException(ManufacturingErrors.ItemUnitNotInStock, unit.SerialNumber);
        }
        if (unit.LocationId == command.LocationId)
        {
            return await queries.GetAsync(unit.ItemUnitId, cancellationToken); // a retry
        }
        if (unit.LocationId is not null)
        {
            throw new ErpException(ManufacturingErrors.ItemUnitLocationKnown, unit.SerialNumber);
        }
        // The balance is locked, so its stock and the units there can't change meanwhile.
        if (await db.ItemUnits.CountAsync(row => row.ItemId == item.ItemId && row.LocationId == command.LocationId, cancellationToken) >= (balance?.QuantityOnHand ?? 0))
        {
            throw new ErpException(ManufacturingErrors.ItemUnitOverStock, item.ItemCode, location.LocationCode);
        }
        unit.LocationId = command.LocationId;
        unit.LocatedSince = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(unit.ItemUnitId, cancellationToken);
    }
}

/// <summary>Which units to list; see ItemUnitsController.List. An empty filter lists them all.</summary>
public sealed record ItemUnitFilter(
    int? ItemId, int? ProductionOrderId, string? Status, int? LocationId, int? TransferId, int? ShipmentId, int? OrderLineId, int? ReturnId, bool WithoutLocation);

/// <summary>Reads units of serial-numbered items.</summary>
public sealed class ItemUnitQueries(ManufacturingDbContext db)
{
    /// <summary>Units by item and serial number.</summary>
    public async Task<Paged<ItemUnitDetails>> ListAsync(ItemUnitFilter filter, PageRequest paging, CancellationToken cancellationToken)
    {
        var page = await Rows(db.ItemUnits
                .Where(unit => filter.ItemId == null || unit.ItemId == filter.ItemId)
                .Where(unit => filter.ProductionOrderId == null || unit.ProductionOrderId == filter.ProductionOrderId)
                .Where(unit => filter.Status == null || unit.Status == filter.Status)
                .Where(unit => filter.LocationId == null || unit.LocationId == filter.LocationId)
                .Where(unit => filter.TransferId == null || unit.ItemUnitTransfers.Any(move => move.TransferId == filter.TransferId))
                .Where(unit => filter.ShipmentId == null || unit.ShipmentId == filter.ShipmentId)
                .Where(unit => filter.OrderLineId == null || unit.Shipment!.OrderLineId == filter.OrderLineId)
                .Where(unit => filter.ReturnId == null || unit.ItemUnitReturns.Any(back => back.ReturnId == filter.ReturnId))
                .Where(unit => !filter.WithoutLocation || (unit.Status == ItemUnitStatus.InStock && unit.LocationId == null))
                .OrderBy(unit => unit.ProductionOrder.Item.ItemCode).ThenBy(unit => unit.SerialNumber))
            .ToPageAsync(paging, cancellationToken);
        return new Paged<ItemUnitDetails>([.. page.Items.Select(Details)], page.Page, page.PageSize, page.Total);
    }

    /// <summary>One unit, or 404 item_unit_not_found.</summary>
    public async Task<ItemUnitDetails> GetAsync(int itemUnitId, CancellationToken cancellationToken) =>
        Details(await Rows(db.ItemUnits.Where(unit => unit.ItemUnitId == itemUnitId)).SingleOrDefaultAsync(cancellationToken)
                ?? throw new ErpException(ManufacturingErrors.ItemUnitNotFound, itemUnitId));

    private sealed record Row(ItemUnit Unit, string ItemCode, string OrderNo, string? LocationCode);

    private static IQueryable<Row> Rows(IQueryable<ItemUnit> units) =>
        units.AsNoTracking().Select(unit => new Row(
            unit, unit.ProductionOrder.Item.ItemCode, unit.ProductionOrder.OrderNo, unit.Location == null ? null : unit.Location.LocationCode));

    private static ItemUnitDetails Details(Row row) => new(
        row.Unit.ItemUnitId, row.Unit.ItemId, row.ItemCode, row.Unit.SerialNumber, row.Unit.Status, ItemUnitStatus.Label(row.Unit.Status), row.Unit.ProductionOrderId,
        row.OrderNo, row.Unit.ShipmentId, row.Unit.ProductionReceiptId, row.Unit.LocationId, row.LocationCode, row.Unit.LocatedSince);
}
