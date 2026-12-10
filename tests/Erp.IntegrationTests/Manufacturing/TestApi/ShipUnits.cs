using Erp.Inventory.Data;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Inventory;
using Erp.Shared.Contracts.Manufacturing;
using Microsoft.EntityFrameworkCore;

namespace Erp.IntegrationTests.Manufacturing.TestApi;

/// <summary>
/// Ships serialized units the way Sales' shipment command will (SAL-16): it posts the SALE_ISSUE movement, writes the
/// shipment and the order line's shipped quantity, then asks P2M's <see cref="IItemUnits"/> to mark the units shipped,
/// all in one command. Returns the shipment's id. The Sales API isn't on this branch.
/// </summary>
public sealed record ShipUnits(int OrderLineId, int ItemId, int LocationId, IReadOnlyList<string> SerialNumbers) : ICreateCommand<int>;

internal sealed class ShipUnitsHandler(InventoryDbContext inventory, IStockPosting stock, IItemUnits units, TimeProvider time) : ICommandHandler<ShipUnits, int>
{
    public async Task<int> HandleAsync(ShipUnits command, CancellationToken cancellationToken)
    {
        decimal quantity = command.SerialNumbers.Count;
        var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        var movement = (await stock.PostAsync(
            [new StockMovementRequest(StockMovementType.SaleIssue, command.LocationId, command.ItemId, quantity, today)], cancellationToken))[0];
        var shipment = (await inventory.Database.SqlQuery<int>(
                $"""
                INSERT INTO sales.shipment (order_line_id, item_id, location_id, quantity, movement_id)
                VALUES ({command.OrderLineId}, {command.ItemId}, {command.LocationId}, {quantity}, {movement})
                RETURNING shipment_id AS "Value"
                """)
            .ToListAsync(cancellationToken)).Single();
        await inventory.Database.ExecuteSqlAsync(
            $"UPDATE sales.sales_order_line SET shipped_quantity = shipped_quantity + {quantity} WHERE order_line_id = {command.OrderLineId}", cancellationToken);
        await units.MarkShippedAsync(shipment, command.ItemId, command.SerialNumbers, cancellationToken);
        return shipment;
    }
}
