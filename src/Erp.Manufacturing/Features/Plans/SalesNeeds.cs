using System.Globalization;
using Erp.Manufacturing.Data;
using Erp.Manufacturing.Errors;
using Erp.Shared.Errors;
using Microsoft.EntityFrameworkCore;

namespace Erp.Manufacturing.Features.Plans;

/// <summary>A customer order line, and how much of it plans that aren't closed still have to make.</summary>
internal sealed class SalesNeed
{
    public required SalesOrderLine Line { get; init; }

    /// <summary>Planned less received. Goods already received are left out: they're in stock, or shipped.</summary>
    public required decimal StillToMake { get; init; }
}

/// <summary>
/// MFG-8: plans don't make goods for a customer order that have already shipped. Shipped goods may come from stock or
/// from a plan, so what's shipped is compared with what plans still have to make, not with all they ever planned.
/// </summary>
internal static class SalesNeeds
{
    public static IQueryable<SalesNeed> SalesNeedsNow(this ManufacturingDbContext db) =>
        db.SalesOrderLines.AsNoTracking().Select(line => new SalesNeed
        {
            Line = line,
            StillToMake = line.ProductionPlanLines
                .Where(planned => planned.ProductionPlan.Status != PlanStatus.Closed)
                .Sum(planned => planned.PlannedQuantity - planned.ProductionOrders.Sum(order => order.ReceivedQuantity)),
        });

    /// <summary>
    /// 409 planned_beyond_left_to_ship when plans would make more for one of these order lines than is left to ship.
    /// Call it with the plan lines saved and the customer orders locked: shipping waits for the same lock.
    /// </summary>
    public static async Task EnsureLeftToShipAsync(this ManufacturingDbContext db, IReadOnlyCollection<int> orderLineIds, CancellationToken cancellationToken)
    {
        var over = await db.SalesNeedsNow()
            .Where(need => orderLineIds.Contains(need.Line.OrderLineId) && need.Line.ShippedQuantity + need.StillToMake > need.Line.Quantity)
            .OrderBy(need => need.Line.OrderLineId)
            .Select(need => new { need.Line.Order.OrderNo, need.Line.Quantity, need.Line.ShippedQuantity, need.StillToMake })
            .FirstOrDefaultAsync(cancellationToken);
        if (over is not null)
        {
            throw new ErpException(ManufacturingErrors.PlannedBeyondLeftToShip,
                over.OrderNo, Number(over.Quantity), Number(over.ShippedQuantity), Number(over.StillToMake));
        }
    }

    private static string Number(decimal quantity) => quantity.ToString("0.###", CultureInfo.InvariantCulture);
}
