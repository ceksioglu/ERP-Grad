using System.Globalization;
using Erp.Inventory.Data;
using Erp.Inventory.Errors;
using Erp.Shared.Contracts.Inventory;
using Erp.Shared.Data;
using Erp.Shared.Errors;
using Erp.Shared.Rules;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Inventory.Posting;

/// <summary>
/// The real <see cref="IStockPosting"/>. The database does part of the work: the update_stock_balance trigger changes
/// the balance and refuses to let it go below zero today (stock_not_negative, 409 insufficient_stock), and constraints
/// check quantities, reasons and reversals. This class checks the rest: dates, whole quantities, inactive locations,
/// earlier days (INV-5) and, before the command commits, documents (INV-2).
/// </summary>
internal sealed class StockPosting(InventoryDbContext inventory, IUnitOfWork unit, ICurrentUser user, IPostingRules rules, TimeProvider time)
    : IStockPosting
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

    /// <summary>
    /// INV-2: the document each movement type needs, as in database/tests/consistency-checks.sql. Adjustments and
    /// reversals need none. A test checks this list against the foreign keys that point at stock_movement.
    /// </summary>
    internal static readonly IReadOnlyList<(string Table, string Column, string[] Types)> Documents =
    [
        ("sales.shipment", "movement_id", ["SALE_ISSUE"]),
        ("sales.sales_return", "movement_id", ["SALE_RETURN"]),
        ("production.material_movement", "movement_id", ["PROD_ISSUE", "PROD_RETURN"]),
        ("production.production_receipt", "movement_id", ["PROD_RECEIPT"]),
        ("purchasing.goods_receipt_line", "movement_id", ["RECEIPT"]),
        ("purchasing.purchase_return", "movement_id", ["PURCHASE_RETURN"]),
        ("inventory.stock_transfer", "out_movement_id", ["TRANSFER_OUT"]),
        ("inventory.stock_transfer", "in_movement_id", ["TRANSFER_IN"]),
    ];

    private static readonly string MissingDocumentsSql =
        """
        SELECT m.movement_id AS "Value" FROM inventory.stock_movement m
        WHERE m.movement_id = ANY ({0})
          AND m.movement_type NOT IN ('ADJUSTMENT_IN', 'ADJUSTMENT_OUT', 'REVERSAL_IN', 'REVERSAL_OUT')
          AND NOT (
        """
        + string.Join("\n     OR ", Documents.Select(document =>
            $"(m.movement_type IN ({string.Join(", ", document.Types.Select(type => $"'{type}'"))}) "
            + $"AND EXISTS (SELECT 1 FROM {document.Table} d WHERE d.{document.Column} = m.movement_id))"))
        + ")\nORDER BY m.movement_id";

    /// <summary>INV-9: where these movements left fewer units in stock than there are serial numbers.</summary>
    private const string UnnamedUnitsSql =
        """
        SELECT i.item_code || ' at ' || l.location_code AS "Value"
        FROM (SELECT DISTINCT item_id, location_id FROM inventory.stock_movement WHERE movement_id = ANY ({0})) moved
        JOIN core.item i ON i.item_id = moved.item_id AND i.is_serialized
        JOIN inventory.stock_location l ON l.location_id = moved.location_id
        JOIN inventory.stock_balance b ON b.item_id = moved.item_id AND b.location_id = moved.location_id
        WHERE b.quantity_on_hand < (SELECT count(*) FROM production.item_unit u WHERE u.item_id = moved.item_id AND u.location_id = moved.location_id)
        ORDER BY 1
        """;

    /// <summary>
    /// INV-9: the shipments these movements posted or reversed whose units don't match. A shipment has a unit for each one
    /// it took; a reversed one has none left. Unlike the totals above, this also sees a forgotten call when a unit has no
    /// location yet, and when stock comes back.
    /// </summary>
    private const string UnmatchedShipmentsSql =
        """
        SELECT x.shipment_id || ' (' || x.linked || ' linked, ' || x.expected || ' expected)' AS "Value"
        FROM (
            SELECT s.shipment_id,
                   (SELECT count(*) FROM production.item_unit u WHERE u.shipment_id = s.shipment_id) AS linked,
                   CASE WHEN EXISTS (SELECT 1 FROM inventory.stock_movement r WHERE r.reverses_movement_id = s.movement_id)
                        THEN 0 ELSE trim_scale(s.quantity) END AS expected
            FROM sales.shipment s
            JOIN core.item i ON i.item_id = s.item_id AND i.is_serialized
            WHERE s.movement_id IN (SELECT COALESCE(m.reverses_movement_id, m.movement_id) FROM inventory.stock_movement m WHERE m.movement_id = ANY ({0}))) x
        WHERE x.linked <> x.expected
        ORDER BY x.shipment_id
        """;

    /// <summary>INV-9: the customer returns these movements posted without a unit for each one that came back.</summary>
    private const string UnmatchedReturnsSql =
        """
        SELECT x.return_id || ' (' || x.linked || ' linked, ' || x.expected || ' expected)' AS "Value"
        FROM (
            SELECT r.return_id, trim_scale(r.quantity) AS expected,
                   (SELECT count(*) FROM production.item_unit_return u WHERE u.return_id = r.return_id) AS linked
            FROM sales.sales_return r
            JOIN core.item i ON i.item_id = r.item_id AND i.is_serialized
            WHERE r.movement_id = ANY ({0})) x
        WHERE x.linked <> x.expected
        ORDER BY x.return_id
        """;

    private static readonly HashSet<StockMovementType> Outgoing =
    [
        StockMovementType.PurchaseReturn, StockMovementType.SaleIssue, StockMovementType.ProdIssue,
        StockMovementType.TransferOut, StockMovementType.AdjustmentOut,
    ];

    // The movements this command posted, for the INV-2 and INV-9 checks before it commits.
    private readonly List<int> posted = [];

    private DateOnly Today => DateOnly.FromDateTime(time.GetLocalNow().DateTime);

    public async Task<IReadOnlyList<int>> PostAsync(IReadOnlyList<StockMovementRequest> movements, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(movements);
        if (movements.Any(movement => movement.Type is StockMovementType.ReversalIn or StockMovementType.ReversalOut))
        {
            throw new ArgumentException("Reversals are posted with IStockPosting.ReverseAsync.", nameof(movements));
        }
        foreach (var movement in movements)
        {
            rules.EnsureNotInFuture(movement.MovedOn); // CORE-7
            if ((movement.Type is StockMovementType.AdjustmentIn or StockMovementType.AdjustmentOut) && string.IsNullOrWhiteSpace(movement.Reason))
            {
                throw new ErpException(InventoryErrors.ReasonRequired);
            }
        }
        await rules.EnsureWholeQuantitiesAsync([.. movements.Select(movement => new ItemQuantity(movement.ItemId, movement.Quantity))], cancellationToken); // CORE-6
        await EnsureActiveAsync([.. movements.Select(movement => movement.LocationId)], cancellationToken);

        // Rule 5: everyone writes in the same order, so the trigger locks balances in the same order. One row per
        // save keeps that order; OrderBy is stable, so movements on one balance keep the caller's order.
        var ids = new int[movements.Count];
        foreach (var (request, index) in movements.Select((request, index) => (request, index))
                     .OrderBy(pair => pair.request.LocationId)
                     .ThenBy(pair => pair.request.ItemId))
        {
            ids[index] = await InsertAsync(Codes[request.Type], request.LocationId, request.ItemId, request.Quantity, request.MovedOn, request.Reason, null, cancellationToken);
        }

        // INV-5: stock taken out on an earlier day may have been needed by a movement since. The trigger has locked
        // these balances, so nobody else posts to them until this command ends.
        foreach (var balance in movements.Where(movement => Outgoing.Contains(movement.Type) && movement.MovedOn < Today)
                     .GroupBy(movement => (movement.LocationId, movement.ItemId))
                     .OrderBy(group => group.Key))
        {
            await EnsureNeverNegativeAsync(balance.Key.LocationId, balance.Key.ItemId, balance.Min(movement => movement.MovedOn), cancellationToken);
        }
        return ids;
    }

    public async Task<int> ReverseAsync(int movementId, string reason, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ErpException(InventoryErrors.ReasonRequired);
        }
        var original = await inventory.StockMovements.AsNoTracking()
                           .Where(movement => movement.MovementId == movementId)
                           .Select(movement => new { movement.LocationId, movement.ItemId, movement.Quantity, movement.Direction })
                           .SingleOrDefaultAsync(cancellationToken)
                       ?? throw new ErpException(InventoryErrors.MovementNotFound, movementId);
        if (original.Direction is not { } direction) // only reversals have none
        {
            throw new ErpException(InventoryErrors.ReversalCannotBeReversed, movementId);
        }
        await EnsureActiveAsync([original.LocationId], cancellationToken);
        // Dated today, so only today's balance can go negative, and the database checks that.
        return await InsertAsync(direction > 0 ? "REVERSAL_OUT" : "REVERSAL_IN", original.LocationId, original.ItemId, original.Quantity, Today, reason, movementId, cancellationToken);
    }

    private async Task<int> InsertAsync(
        string type, int locationId, int itemId, decimal quantity, DateOnly movedOn, string? reason, int? reverses, CancellationToken cancellationToken)
    {
        var movement = new StockMovement
        {
            MovementType = type,
            LocationId = locationId,
            ItemId = itemId,
            Quantity = quantity,
            MovedOn = movedOn,
            RecordedBy = user.EmployeeId,
            Reason = reason,
            ReversesMovementId = reverses,
        };
        inventory.StockMovements.Add(movement);
        await inventory.SaveChangesAsync(cancellationToken);
        if (posted.Count == 0)
        {
            unit.BeforeCommit(EnsureDocumentsAsync);
            unit.BeforeCommit(EnsureShipmentsMatchUnitsAsync);
            unit.BeforeCommit(EnsureReturnsMatchUnitsAsync);
            unit.BeforeCommit(EnsureUnitsNamedAsync);
        }
        posted.Add(movement.MovementId);
        return movement.MovementId;
    }

    /// <summary>
    /// Refuses an inactive location, and holds a share lock on each location until the command ends, so it can't be
    /// deactivated meanwhile (deactivating takes an update lock and then checks the stock).
    /// </summary>
    private async Task EnsureActiveAsync(int[] locationIds, CancellationToken cancellationToken)
    {
        var ids = locationIds.Distinct().Order().ToArray();
        var locations = await inventory.StockLocations
            .FromSql($"SELECT * FROM inventory.stock_location WHERE location_id = ANY ({ids}) ORDER BY location_id FOR SHARE")
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        if (locations.FirstOrDefault(location => !location.IsActive) is { } inactive)
        {
            throw new ErpException(InventoryErrors.LocationInactive, inactive.LocationCode);
        }
    }

    private async Task EnsureNeverNegativeAsync(int locationId, int itemId, DateOnly from, CancellationToken cancellationToken)
    {
        var days = await inventory.Database.SqlQuery<DateOnly>(
                $"""
                SELECT d.moved_on AS "Value" FROM (
                    SELECT m.moved_on, sum(sum(m.quantity * t.direction)) OVER (ORDER BY m.moved_on) AS balance
                    FROM inventory.stock_movement m JOIN inventory.movement_type t ON t.movement_type = m.movement_type
                    WHERE m.location_id = {locationId} AND m.item_id = {itemId}
                    GROUP BY m.moved_on) d
                WHERE d.moved_on >= {from} AND d.balance < 0
                ORDER BY d.moved_on
                LIMIT 1
                """)
            .ToListAsync(cancellationToken);
        if (days.Count > 0)
        {
            var item = await inventory.Items.Where(row => row.ItemId == itemId).Select(row => row.ItemCode).SingleAsync(cancellationToken);
            var location = await inventory.StockLocations.Where(row => row.LocationId == locationId).Select(row => row.LocationCode).SingleAsync(cancellationToken);
            throw new ErpException(InventoryErrors.StockNegativeOnDate, item, location, days[0].ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }
    }

    /// <summary>INV-2, just before the command commits: every movement it posted, other than an adjustment or a reversal, has its document.</summary>
    private async Task EnsureDocumentsAsync(CancellationToken cancellationToken)
    {
        var missing = await inventory.Database.SqlQueryRaw<int>(MissingDocumentsSql, posted.ToArray()).ToListAsync(cancellationToken);
        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                $"INV-2: stock movement {string.Join(", ", missing)} has no document. In the same command, insert the row that points at it "
                + "(a shipment, goods receipt line, material movement, ...), or post an adjustment instead.");
        }
    }

    /// <summary>
    /// INV-9, just before the command commits: a shipment of a serial-numbered item is linked to a unit for each one it
    /// took, and a reversed shipment to none. A shipment from before serial numbers were kept has no units to compare;
    /// UndoShipmentAsync itself refuses that one.
    /// </summary>
    private async Task EnsureShipmentsMatchUnitsAsync(CancellationToken cancellationToken)
    {
        var unmatched = await inventory.Database.SqlQueryRaw<string>(UnmatchedShipmentsSql, posted.ToArray()).ToListAsync(cancellationToken);
        if (unmatched.Count > 0)
        {
            throw new InvalidOperationException(
                $"INV-9: the serial numbers of shipment {string.Join(", ", unmatched)} don't match its stock. In the same command, call "
                + "IItemUnits.MarkShippedAsync for a shipment, or UndoShipmentAsync when you reverse one.");
        }
    }

    /// <summary>INV-9, just before the command commits: a customer return of a serial-numbered item names each unit that came back.</summary>
    private async Task EnsureReturnsMatchUnitsAsync(CancellationToken cancellationToken)
    {
        var unmatched = await inventory.Database.SqlQueryRaw<string>(UnmatchedReturnsSql, posted.ToArray()).ToListAsync(cancellationToken);
        if (unmatched.Count > 0)
        {
            throw new InvalidOperationException(
                $"INV-9: the serial numbers of return {string.Join(", ", unmatched)} don't match its stock. In the same command, call "
                + "IItemUnits.MarkReturnedAsync.");
        }
    }

    /// <summary>
    /// INV-9, just before the command commits: stock of a serial-numbered item leaves only with its serial numbers named, so
    /// a location never has more serial numbers than stock. Stock from before serial numbers were kept may have none.
    /// </summary>
    private async Task EnsureUnitsNamedAsync(CancellationToken cancellationToken)
    {
        var unnamed = await inventory.Database.SqlQueryRaw<string>(UnnamedUnitsSql, posted.ToArray()).ToListAsync(cancellationToken);
        if (unnamed.Count > 0)
        {
            throw new InvalidOperationException(
                $"INV-9: {string.Join(", ", unnamed)} has more serial numbers than stock. In the same command, name the units that left "
                + "through IItemUnits, such as MarkShippedAsync for a shipment.");
        }
    }
}
