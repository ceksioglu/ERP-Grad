using Erp.Inventory.Data;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Inventory;
using Erp.Shared.Contracts.Manufacturing;
using Microsoft.EntityFrameworkCore;

namespace Erp.IntegrationTests.Manufacturing.TestApi;

/// <summary>
/// Takes shipped units back like Sales' return command, on any day and with a free invoice and credit note, so tests reach
/// what Sales' own rules refuse first. With ForgetUnits it leaves the units out, the mistake INV-9's check before the
/// commit is there for. Returns the return's id.
/// </summary>
public sealed record ReturnUnits(
    int OrderLineId, int ItemId, int LocationId, DateOnly ReturnedOn, IReadOnlyList<string> SerialNumbers, bool ForgetUnits = false) : ICreateCommand<int>;

internal sealed class ReturnUnitsHandler(InventoryDbContext inventory, IStockPosting stock, IItemUnits units) : ICommandHandler<ReturnUnits, int>
{
    public async Task<int> HandleAsync(ReturnUnits command, CancellationToken cancellationToken)
    {
        decimal quantity = command.SerialNumbers.Count;
        var number = $"T-{Random.Shared.Next(1_000_000_000):D9}";
        var movement = (await stock.PostAsync(
            [new StockMovementRequest(StockMovementType.SaleReturn, command.LocationId, command.ItemId, quantity, command.ReturnedOn)], cancellationToken))[0];
        var id = (await inventory.Database.SqlQuery<int>(
                $"""
                WITH sold AS (SELECT order_id FROM sales.sales_order_line WHERE order_line_id = {command.OrderLineId}),
                invoice AS (
                    INSERT INTO sales.customer_invoice (invoice_no, order_id, issued_on, due_on, subtotal_amount, tax_amount, issued_by)
                    SELECT {number}, order_id, {command.ReturnedOn}, {command.ReturnedOn}, 0, 0, 1 FROM sold RETURNING invoice_id, order_id),
                note AS (
                    INSERT INTO sales.credit_note (credit_note_no, invoice_id, order_id, issued_on, reason, subtotal_amount, tax_amount, issued_by)
                    SELECT {number}, invoice_id, order_id, {command.ReturnedOn}, 'Test', 0, 0, 1 FROM invoice RETURNING credit_note_id, order_id)
                INSERT INTO sales.sales_return (credit_note_id, order_id, order_line_id, item_id, location_id, quantity, movement_id)
                SELECT credit_note_id, order_id, {command.OrderLineId}, {command.ItemId}, {command.LocationId}, {quantity}, {movement} FROM note
                RETURNING return_id AS "Value"
                """)
            .ToListAsync(cancellationToken)).Single();
        await inventory.Database.ExecuteSqlAsync(
            $"UPDATE sales.sales_order_line SET returned_quantity = returned_quantity + {quantity} WHERE order_line_id = {command.OrderLineId}", cancellationToken);
        if (!command.ForgetUnits)
        {
            await units.MarkReturnedAsync(id, command.SerialNumbers, cancellationToken);
        }
        return id;
    }
}
