using Erp.Inventory.Data;
using Erp.Inventory.Errors;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Erp.Shared.Resources;
using Microsoft.EntityFrameworkCore;

namespace Erp.Inventory.Features.Stock;

/// <summary>How much of an item a location holds.</summary>
/// <param name="LocationId">The location's id.</param>
/// <param name="LocationCode">The location's code.</param>
/// <param name="ItemId">The item's id.</param>
/// <param name="ItemCode">The item's code.</param>
/// <param name="ItemName">The item's name.</param>
/// <param name="UnitCode">The item's unit, such as PIECE.</param>
/// <param name="UnitLabel">The unit, in the caller's language.</param>
/// <param name="Quantity">On hand: now, or at the end of the day asked for.</param>
public sealed record StockBalanceRow(int LocationId, string LocationCode, int ItemId, string ItemCode, string ItemName, string UnitCode, string UnitLabel, decimal Quantity);

/// <summary>One stock movement.</summary>
/// <param name="MovementId">The movement's id.</param>
/// <param name="MovementType">Its type, such as SALE_ISSUE.</param>
/// <param name="MovementTypeLabel">The type, in the caller's language.</param>
/// <param name="Direction">IN or OUT.</param>
/// <param name="LocationId">The location's id.</param>
/// <param name="LocationCode">The location's code.</param>
/// <param name="ItemId">The item's id.</param>
/// <param name="ItemCode">The item's code.</param>
/// <param name="ItemName">The item's name.</param>
/// <param name="UnitCode">The item's unit.</param>
/// <param name="UnitLabel">The unit, in the caller's language.</param>
/// <param name="Quantity">How much, always positive.</param>
/// <param name="MovedOn">The day the stock moved.</param>
/// <param name="RecordedById">The employee who recorded it.</param>
/// <param name="RecordedByNo">That employee's number.</param>
/// <param name="RecordedByName">That employee's name.</param>
/// <param name="RecordedAt">When it was recorded (UTC).</param>
/// <param name="Reason">Why, for adjustments and reversals.</param>
/// <param name="ReversesMovementId">For a reversal: the movement it takes back.</param>
/// <param name="ReversedByMovementId">The reversal that took this movement back, if any.</param>
public sealed record MovementDetails(
    int MovementId, string MovementType, string MovementTypeLabel, string Direction,
    int LocationId, string LocationCode, int ItemId, string ItemCode, string ItemName, string UnitCode, string UnitLabel,
    decimal Quantity, DateOnly MovedOn, int RecordedById, string RecordedByNo, string RecordedByName, DateTime RecordedAt,
    string? Reason, int? ReversesMovementId, int? ReversedByMovementId);

/// <summary>An item whose stock is below its reorder level.</summary>
/// <param name="ItemId">The item's id.</param>
/// <param name="ItemCode">The item's code.</param>
/// <param name="ItemName">The item's name.</param>
/// <param name="UnitCode">The item's unit.</param>
/// <param name="UnitLabel">The unit, in the caller's language.</param>
/// <param name="ReorderLevel">The level below which it should be bought or made.</param>
/// <param name="OnHand">What all locations hold now.</param>
/// <param name="Shortfall">Reorder level minus on hand.</param>
public sealed record BelowReorderRow(int ItemId, string ItemCode, string ItemName, string UnitCode, string UnitLabel, decimal ReorderLevel, decimal OnHand, decimal Shortfall);

/// <summary>Reads stock: balances (now or on a past day), movements and the reorder list.</summary>
public sealed class StockQueries(InventoryDbContext inventory)
{
    /// <summary>
    /// Balances, by location then item. With <paramref name="onDate"/>, as they were at the end of that day,
    /// computed from the movements. Zero balances are left out unless <paramref name="includeZero"/>.
    /// </summary>
    public async Task<Paged<StockBalanceRow>> BalancesAsync(
        int? locationId, int? itemId, string? categoryCode, DateOnly? onDate, bool includeZero, PageRequest paging, CancellationToken cancellationToken)
    {
        var balances = onDate is { } day
            ? from movement in inventory.StockMovements
              join type in inventory.MovementTypes on movement.MovementType equals type.MovementType1
              where movement.MovedOn <= day
              group movement.Quantity * type.Direction by new { movement.LocationId, movement.ItemId } into balance
              select new { balance.Key.LocationId, balance.Key.ItemId, Quantity = balance.Sum() }
            : inventory.StockBalances.Select(balance => new { balance.LocationId, balance.ItemId, Quantity = balance.QuantityOnHand });

        var rows =
            from balance in balances
            join location in inventory.StockLocations on balance.LocationId equals location.LocationId
            join item in inventory.Items on balance.ItemId equals item.ItemId
            where (locationId == null || balance.LocationId == locationId)
                  && (itemId == null || balance.ItemId == itemId)
                  && (categoryCode == null || item.CategoryCode == categoryCode)
                  && (includeZero || balance.Quantity != 0)
            orderby location.LocationCode, item.ItemCode
            select new StockBalanceRow(location.LocationId, location.LocationCode, item.ItemId, item.ItemCode, item.ItemName, item.UnitCode, "", balance.Quantity);

        var page = await rows.ToPageAsync(paging, cancellationToken);
        return new Paged<StockBalanceRow>([.. page.Items.Select(row => row with { UnitLabel = Labels.Unit(row.UnitCode) })], page.Page, page.PageSize, page.Total);
    }

    /// <summary>Movements, newest first, filtered by item, location, type and a range of days.</summary>
    public async Task<Paged<MovementDetails>> MovementsAsync(
        int? itemId, int? locationId, string? movementType, DateOnly? from, DateOnly? to, PageRequest paging, CancellationToken cancellationToken)
    {
        var page = await Project(inventory.StockMovements
                .Where(movement => (itemId == null || movement.ItemId == itemId)
                                   && (locationId == null || movement.LocationId == locationId)
                                   && (movementType == null || movement.MovementType == movementType)
                                   && (from == null || movement.MovedOn >= from)
                                   && (to == null || movement.MovedOn <= to))
                .OrderByDescending(movement => movement.MovedOn)
                .ThenByDescending(movement => movement.MovementId))
            .ToPageAsync(paging, cancellationToken);
        return new Paged<MovementDetails>([.. page.Items.Select(Labelled)], page.Page, page.PageSize, page.Total);
    }

    /// <summary>One movement, or 404 movement_not_found.</summary>
    public async Task<MovementDetails> MovementAsync(int movementId, CancellationToken cancellationToken) =>
        Labelled(await Project(inventory.StockMovements.Where(movement => movement.MovementId == movementId)).SingleOrDefaultAsync(cancellationToken)
                 ?? throw new ErpException(InventoryErrors.MovementNotFound, movementId));

    /// <summary>Active items with a reorder level whose stock, over all locations, is below it. By item code.</summary>
    public async Task<Paged<BelowReorderRow>> BelowReorderAsync(PageRequest paging, CancellationToken cancellationToken)
    {
        var page = await inventory.Items.AsNoTracking()
            .Where(item => item.IsActive && item.ReorderLevel != null)
            .Select(item => new { item, OnHand = item.StockBalances.Sum(balance => (decimal?)balance.QuantityOnHand) ?? 0 })
            .Where(row => row.OnHand < row.item.ReorderLevel)
            .OrderBy(row => row.item.ItemCode)
            .Select(row => new BelowReorderRow(
                row.item.ItemId, row.item.ItemCode, row.item.ItemName, row.item.UnitCode, "",
                row.item.ReorderLevel!.Value, row.OnHand, row.item.ReorderLevel!.Value - row.OnHand))
            .ToPageAsync(paging, cancellationToken);
        return new Paged<BelowReorderRow>([.. page.Items.Select(row => row with { UnitLabel = Labels.Unit(row.UnitCode) })], page.Page, page.PageSize, page.Total);
    }

    // Filter and sort before this: EF can't translate a condition on a record it built.
    private IQueryable<MovementDetails> Project(IQueryable<StockMovement> movements) =>
        movements.AsNoTracking().Select(movement => new MovementDetails(
            movement.MovementId,
            movement.MovementType,
            "",
            movement.MovementTypeNavigation.Direction > 0 ? "IN" : "OUT",
            movement.LocationId,
            movement.Location.LocationCode,
            movement.ItemId,
            movement.Item.ItemCode,
            movement.Item.ItemName,
            movement.Item.UnitCode,
            "",
            movement.Quantity,
            movement.MovedOn,
            movement.RecordedBy,
            movement.RecordedByNavigation.EmployeeNo,
            movement.RecordedByNavigation.FirstName + " " + movement.RecordedByNavigation.LastName,
            movement.RecordedAt,
            movement.Reason,
            movement.ReversesMovementId,
            inventory.StockMovements.Where(reversal => reversal.ReversesMovementId == movement.MovementId).Select(reversal => (int?)reversal.MovementId).FirstOrDefault()));

    private static MovementDetails Labelled(MovementDetails movement) =>
        movement with { MovementTypeLabel = Labels.MovementType(movement.MovementType), UnitLabel = Labels.Unit(movement.UnitCode) };
}
