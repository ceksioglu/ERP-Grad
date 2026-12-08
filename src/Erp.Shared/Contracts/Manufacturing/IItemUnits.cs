namespace Erp.Shared.Contracts.Manufacturing;

/// <summary>
/// Serialized units of finished goods (production.item_unit). Owner: ceksioglu (Manufacturing). Used by Sales (SAL-16).
/// </summary>
public interface IItemUnits
{
    /// <summary>
    /// Marks these units of the item as shipped and links them to the shipment. Call it in the command that posts
    /// the shipment, after the shipment row exists. Each serial number must be a unit of this item that's in stock;
    /// otherwise a 409 error, and nothing in the command is saved.
    /// </summary>
    Task MarkShippedAsync(int shipmentId, int itemId, IReadOnlyList<string> serialNumbers, CancellationToken cancellationToken);
}
