using Erp.Sales.Data;
using Erp.Sales.Errors;
using Erp.Shared.Contracts.Sales;
using Erp.Shared.Data;
using Erp.Shared.Errors;
using Microsoft.EntityFrameworkCore;

namespace Erp.Sales.Features.Planning;

internal sealed class SalesPlanning(SalesDbContext db, IUnitOfWork unit) : ISalesPlanning
{
    public async Task AddPlannedQuantityAsync(int orderLineId, decimal quantity, CancellationToken cancellationToken)
    {
        if (unit.Transaction is null)
            throw new InvalidOperationException("Sales planning must run inside the caller's command.");

        if (decimal.Round(quantity, 3) != quantity)
            throw new ErpException(SalesErrors.InvalidPlannedQuantityPrecision);

        // Lock the line without conflicting with foreign-key references to it from production plans.
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM sales.sales_order_line WHERE order_line_id = {orderLineId} FOR NO KEY UPDATE",
            cancellationToken);
        var lines = db.SalesOrderLines.Where(line => line.OrderLineId == orderLineId);
        if (!await lines.AnyAsync(cancellationToken))
            throw new ErpException(SalesErrors.LineNotFound);

        // Keep the change and limits in SQL so concurrent plans cannot overwrite one another.
        var updated = await lines
            .Where(line => line.PlannedQuantity + quantity >= 0 && line.PlannedQuantity + quantity <= line.Quantity)
            .ExecuteUpdateAsync(set => set.SetProperty(line => line.PlannedQuantity, line => line.PlannedQuantity + quantity),
                cancellationToken);
        if (updated != 1)
            throw new ErpException(SalesErrors.PlannedWithinOrdered);
    }
}
