namespace Erp.Shared.Contracts.Manufacturing;

/// <summary>
/// Units of serial-numbered items (production.item_unit), each with its status and location (INV-9).
/// Owner: ceksioglu (Manufacturing). Used by Sales (SAL-16) and Inventory (transfers).
/// <para>
/// Call it for every item, serial-numbered or not: an item without serial numbers takes an empty list and nothing
/// changes. Call it in the command that posts the stock, after the stock is posted and the document row (shipment,
/// return or transfer) is saved: the units are checked against that document and locked until the command ends. After an
/// error, nothing in the command is saved. A command that posts or reverses a shipment, or posts a return, without its
/// call here fails before it commits.
/// </para>
/// </summary>
public interface IItemUnits
{
    /// <summary>
    /// Marks these units as shipped and links them to the shipment. The list has one serial number for each unit of the
    /// shipment's quantity, and each unit must be in stock at the shipment's location by the shipment's day.
    /// 400 serial_numbers_mismatch, serial_numbers_not_allowed, duplicate_serial_number or invalid_serial_number;
    /// 409 item_unit_not_in_stock, item_unit_elsewhere, item_unit_not_there_yet or item_unit_location_unknown.
    /// </summary>
    Task MarkShippedAsync(int shipmentId, int itemId, IReadOnlyList<string> serialNumbers, CancellationToken cancellationToken);

    /// <summary>
    /// Puts a shipment's units back in stock where they left from. Call it when you reverse the shipment's stock movement.
    /// 409 serial_numbers_not_recorded when the shipment doesn't have a serial number for each unit.
    /// </summary>
    Task UndoShipmentAsync(int shipmentId, CancellationToken cancellationToken);

    /// <summary>
    /// Puts the units a customer sent back in stock at the return's location, and records which return brought them. The
    /// list has one serial number for each unit of the return's quantity, and each unit must have been shipped on the
    /// return's order line by the return's day.
    /// 400 serial_numbers_mismatch, serial_numbers_not_allowed, duplicate_serial_number or invalid_serial_number;
    /// 409 item_unit_not_with_customer or item_unit_shipped_later.
    /// </summary>
    Task MarkReturnedAsync(int returnId, IReadOnlyList<string> serialNumbers, CancellationToken cancellationToken);

    /// <summary>
    /// Moves these units with a stock transfer, and records that they moved. The same checks and errors as
    /// <see cref="MarkShippedAsync"/>, at the location the transfer leaves.
    /// </summary>
    Task MoveAsync(int transferId, IReadOnlyList<string> serialNumbers, CancellationToken cancellationToken);

    /// <summary>
    /// Moves a transfer's units back. Call it when you reverse the transfer's stock movements.
    /// 409 item_unit_not_in_stock or item_unit_elsewhere when a unit has left the destination since, and
    /// 409 serial_numbers_not_recorded for a transfer from before units had locations.
    /// </summary>
    Task UndoMoveAsync(int transferId, CancellationToken cancellationToken);
}
