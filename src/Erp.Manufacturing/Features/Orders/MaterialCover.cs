using Erp.Manufacturing.Data;
using Microsoft.EntityFrameworkCore;

namespace Erp.Manufacturing.Features.Orders;

/// <summary>
/// How one component of an order stands on its tightest days, from some day on.
/// </summary>
/// <param name="ItemId">The component.</param>
/// <param name="ItemCode">Its code, for error messages.</param>
/// <param name="RequiredQuantity">How much of it the whole order requires.</param>
/// <param name="Issued">How much of it the order holds now, after every movement.</param>
/// <param name="LeastIssued">The least issued (issues less returns) at the end of any of those days.</param>
/// <param name="LeastIssuedOn">The first day it was that low.</param>
/// <param name="LeastSpare">
/// The least spare at the end of any of those days, scaled by the planned quantity to stay exact:
/// issued × planned − received × required. Zero means the goods received by then used up all of it.
/// </param>
/// <param name="LeastSpareOn">The first day it was that low.</param>
internal sealed record ComponentCover(
    int ItemId, string ItemCode, decimal RequiredQuantity, decimal Issued, decimal LeastIssued, DateOnly LeastIssuedOn, decimal LeastSpare, DateOnly LeastSpareOn);

/// <summary>
/// MFG-18 by date: at the end of every day, the material issued to an order by then (less returns) covers the goods
/// received from it by then, component by component and in proportion (issued × planned ≥ received × required).
/// A receipt or a return dated some day changes every day from then on, so both check each of those days; a backdated
/// receipt can't use material issued later, and a return can't take back material that issues or receipts after it
/// still count on. Call it with the order locked, so its movements can't change meanwhile.
/// </summary>
internal static class MaterialCover
{
    /// <summary>Each component of the order, in BOM line order, and how it stands on its tightest days from <paramref name="from"/> on.</summary>
    public static async Task<IReadOnlyList<ComponentCover>> FromAsync(
        this ManufacturingDbContext db, ProductionOrder order, DateOnly from, CancellationToken cancellationToken)
    {
        var components = await db.ProductionOrderComponents.AsNoTracking()
            .Where(component => component.ProductionOrderId == order.ProductionOrderId)
            .OrderBy(component => component.BomLine.LineNo)
            .Select(component => new { component.ComponentItemId, component.BomLine.ComponentItem.ItemCode, component.RequiredQuantity })
            .ToListAsync(cancellationToken);
        var materials = await db.MaterialMovements.AsNoTracking()
            .Where(material => material.ProductionOrderId == order.ProductionOrderId)
            .Select(material => new
            {
                material.ComponentItemId,
                Change = material.MovementType == "PROD_RETURN" ? -material.Quantity : material.Quantity,
                material.StockMovement.MovedOn,
            })
            .ToListAsync(cancellationToken);
        var receipts = await db.ProductionReceipts.AsNoTracking()
            .Where(receipt => receipt.ProductionOrderId == order.ProductionOrderId)
            .Select(receipt => new { receipt.Quantity, receipt.StockMovement.MovedOn })
            .ToListAsync(cancellationToken);

        // Totals only change on days something moved, so the given day and every later day with a movement are enough.
        var days = materials.Select(material => material.MovedOn).Concat(receipts.Select(receipt => receipt.MovedOn))
            .Where(day => day > from).Append(from).Distinct().Order().ToList();
        var covers = new List<ComponentCover>(components.Count);
        foreach (var component in components)
        {
            var own = materials.Where(material => material.ComponentItemId == component.ComponentItemId).ToList();
            ComponentCover? cover = null;
            foreach (var day in days)
            {
                var issued = own.Where(material => material.MovedOn <= day).Sum(material => material.Change);
                var received = receipts.Where(receipt => receipt.MovedOn <= day).Sum(receipt => receipt.Quantity);
                var spare = issued * order.PlannedQuantity - received * component.RequiredQuantity;
                cover = cover is null
                    ? new ComponentCover(component.ComponentItemId, component.ItemCode, component.RequiredQuantity, own.Sum(material => material.Change), issued, day, spare, day)
                    : cover with
                    {
                        LeastIssued = Math.Min(cover.LeastIssued, issued),
                        LeastIssuedOn = issued < cover.LeastIssued ? day : cover.LeastIssuedOn,
                        LeastSpare = Math.Min(cover.LeastSpare, spare),
                        LeastSpareOn = spare < cover.LeastSpare ? day : cover.LeastSpareOn,
                    };
            }
            covers.Add(cover!);
        }
        return covers;
    }
}
