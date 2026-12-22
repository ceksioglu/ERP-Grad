using Erp.Inventory.Data;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Inventory;
using Erp.Shared.Contracts.Manufacturing;
using Microsoft.EntityFrameworkCore;

namespace Erp.IntegrationTests.Manufacturing.TestApi;

/// <summary>
/// Ships serialized units the way Sales' shipment command will (SAL-16): it posts the SALE_ISSUE movement, writes the
/// shipment and the order line's shipped quantity, then asks P2M's <see cref="IItemUnits"/> to mark the units shipped,
/// all in one command. Returns the shipment's id. The Sales API isn't on this branch. With ForgetUnits it leaves the
/// units out, the mistake INV-9's checks before the commit are there for.
/// </summary>
public sealed record ShipUnits(int OrderLineId, int ItemId, int LocationId, IReadOnlyList<string> SerialNumbers, bool ForgetUnits = false) : ICreateCommand<int>;

/// <summary>Reverses a shipment's stock movement and puts its units back, unless ForgetUnits. Returns the reversal's id.</summary>
public sealed record ReverseShippedUnits(int ShipmentId, bool ForgetUnits = false) : ICommand<int>;

internal sealed class ReverseShippedUnitsHandler(InventoryDbContext inventory, IStockPosting stock, IItemUnits units) : ICommandHandler<ReverseShippedUnits, int>
{
    public async Task<int> HandleAsync(ReverseShippedUnits command, CancellationToken cancellationToken)
    {
        var movement = (await inventory.Database.SqlQuery<int>(
            $"SELECT movement_id AS \"Value\" FROM sales.shipment WHERE shipment_id = {command.ShipmentId}").ToListAsync(cancellationToken)).Single();
        var reversal = await stock.ReverseAsync(movement, "Sent by mistake", cancellationToken);
        await inventory.Database.ExecuteSqlAsync(
            $"UPDATE sales.sales_order_line l SET shipped_quantity = shipped_quantity - s.quantity FROM sales.shipment s WHERE s.shipment_id = {command.ShipmentId} AND l.order_line_id = s.order_line_id",
            cancellationToken);
        if (!command.ForgetUnits)
        {
            await units.UndoShipmentAsync(command.ShipmentId, cancellationToken);
        }
        return reversal;
    }
}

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
        if (!command.ForgetUnits)
        {
            await units.MarkShippedAsync(shipment, command.ItemId, command.SerialNumbers, cancellationToken);
        }
        return shipment;
    }
}
