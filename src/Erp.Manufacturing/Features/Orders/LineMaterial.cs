using Erp.Manufacturing.Data;
using Erp.Manufacturing.Features.Engineering;
using Microsoft.EntityFrameworkCore;

namespace Erp.Manufacturing.Features.Orders;

/// <summary>What the production orders of one plan line make and require together (backend-rules.md, "Calculations").</summary>
internal static class LineMaterial
{
    /// <summary>The line's orders made with this BOM, with their components. Cancelled ones don't count.</summary>
    public static Task<List<ProductionOrder>> OrdersOfLineAsync(
        this ManufacturingDbContext db, int planLineId, int bomId, CancellationToken cancellationToken) =>
        db.ProductionOrders.AsNoTracking()
            .Where(order => order.ProductionPlanLineId == planLineId && order.BomId == bomId && order.Status != OrderStatus.Cancelled)
            .Include(order => order.ProductionOrderComponents)
            .ToListAsync(cancellationToken);

    /// <summary>What an order counts as making: a completed one what it received, as on the plan line (MFG-10).</summary>
    public static decimal Makes(ProductionOrder order) => order.Status == OrderStatus.Completed ? order.ReceivedQuantity : order.PlannedQuantity;

    /// <summary>What the orders count as requiring of a component: no more than what each makes takes.</summary>
    public static decimal Requires(
        IEnumerable<ProductionOrder> orders, BomLine part, decimal baseQuantity, IReadOnlyDictionary<string, bool> fractions) =>
        orders.Sum(order => Math.Min(
            order.ProductionOrderComponents.Where(component => component.ComponentItemId == part.ComponentItemId).Sum(component => component.RequiredQuantity),
            Quantities.RequiredFor(Makes(order), part, baseQuantity, part.ComponentItem, fractions)));

    /// <summary>
    /// How much more of a component the orders require together than one order for all they make would. Splitting a line
    /// normally adds nothing, but an order never requires less than one unit (0.001 where the unit has fractions): 20 orders
    /// for one table each, at 0.3 panels a table, require 20 panels instead of 6. It compares the orders that exist, not the
    /// whole line: a later order can take less and make up for it.
    /// </summary>
    public static decimal Extra(
        IReadOnlyCollection<ProductionOrder> orders, BomLine part, decimal baseQuantity, IReadOnlyDictionary<string, bool> fractions) =>
        Math.Max(0, Requires(orders, part, baseQuantity, fractions)
            - Quantities.RequiredFor(orders.Sum(Makes), part, baseQuantity, part.ComponentItem, fractions));
}
