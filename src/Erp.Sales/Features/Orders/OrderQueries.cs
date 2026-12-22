using Erp.Sales.Data;
using Erp.Sales.Errors;
using Erp.Shared.Errors;
using Erp.Shared.Contracts.Manufacturing;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Sales.Features.Orders;

public sealed class OrderQueries(SalesDbContext db, ICurrentUser user, TimeProvider time, IProductionOrderQueries productionOrders)
{
    public Task<Paged<OrderHeader>> ListAsync(PageRequest paging, CancellationToken ct)
    {
        _ = user.EmployeeId;
        return db.SalesOrders.AsNoTracking().OrderByDescending(order => order.OrderId)
            .Select(order => new OrderHeader(order.OrderId, order.OrderNo, order.CustomerId, order.OrderedOn,
                order.CurrencyCode, order.Status))
            .ToPageAsync(paging, ct);
    }

    public async Task<OrderDetail> GetAsync(int id, CancellationToken ct)
    {
        _ = user.EmployeeId;
        var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        var stockMovements = db.StockMovements.AsNoTracking();
        // Same definition as posting an invoice dated today: a live original
        // stock movement and no reversal. No customer, warehouse or stock writes.
        var posted =
            from shipment in db.Shipments.AsNoTracking()
            join line in db.SalesOrderLines.AsNoTracking() on shipment.OrderLineId equals line.OrderLineId
            join movement in stockMovements on shipment.MovementId equals movement.MovementId
            where line.OrderId == id && movement.MovedOn <= today
                && !stockMovements.Any(reversal => reversal.ReversesMovementId == movement.MovementId)
            group shipment.Quantity by shipment.OrderLineId into quantities
            select new { OrderLineId = quantities.Key, Quantity = quantities.Sum() };

        // Load counters and posting totals in one SQL statement, including an empty order.
        var rows = await (
            from order in db.SalesOrders.AsNoTracking()
            where order.OrderId == id
            from line in order.SalesOrderLines.DefaultIfEmpty()
            join live in posted on line.OrderLineId equals live.OrderLineId into livePostings
            from posting in livePostings.DefaultIfEmpty()
            orderby line.LineNo
            select new
            {
                order.OrderId, order.OrderNo, order.CustomerId, order.OrderedOn, order.CurrencyCode, order.Status,
                Line = line, Serialized = (bool?)line.Item.IsSerialized, Posted = (decimal?)posting.Quantity,
                StillBilledReturns = db.SalesReturns.Where(back => back.OrderLineId == line.OrderLineId && back.CreditNote.CustomerInvoice.Status == "ISSUED")
                    .Sum(back => (decimal?)back.Quantity) ?? 0,
            }).ToListAsync(ct);
        var header = rows.FirstOrDefault() ?? throw new ErpException(SalesErrors.OrderNotFound);
        var actionable = header.Status == "CONFIRMED" && header.OrderedOn <= today;
        var lines = new List<OrderLineView>();
        foreach (var row in rows)
        {
            if (row.Line is not { } line)
                continue;

            var serialized = row.Serialized == true;
            var remaining = Math.Max(0, line.Quantity - line.ShippedQuantity);
            // Same as issuing an invoice: what came back stays on the invoice it was credited on, so the rest can be
            // invoiced. Only goods returned on an invoice that was cancelled since block their line.
            var billable = actionable && line.ReturnedQuantity == row.StillBilledReturns
                ? Math.Max(0, Math.Min(row.Posted ?? 0, line.ShippedQuantity) - line.InvoicedQuantity)
                : 0;
            lines.Add(new(line.OrderLineId, line.OrderId, line.LineNo, line.ItemId,
                line.Quantity, line.UnitPrice, line.TaxRate)
            {
                Progress = new(line.Quantity, line.ShippedQuantity, remaining, billable,
                    actionable && remaining > 0, billable > 0, serialized, today, today),
            });
        }

        return new(header.OrderId, header.OrderNo, header.CustomerId, header.OrderedOn, header.CurrencyCode, header.Status, lines);
    }

    /// <summary>Advisory check for the cancellation screen. The command checks the same rules under the order lock.</summary>
    public async Task<OrderCancellationEligibility> CancellationEligibilityAsync(int id, CancellationToken ct)
    {
        _ = user.EmployeeId;
        var status = await db.SalesOrders.AsNoTracking().Where(order => order.OrderId == id)
            .Select(order => order.Status).SingleOrDefaultAsync(ct) ?? throw new ErpException(SalesErrors.OrderNotFound);
        var (error, planNo) = await FindCancellationBlockAsync(db, productionOrders, id, status, ct);
        return new(error is null, error?.Code, planNo);
    }

    internal static async Task<(ErpError? Error, string? PlanNo)> FindCancellationBlockAsync(
        SalesDbContext db, IProductionOrderQueries productionOrders, int id, string status, CancellationToken ct)
    {
        if (status != "CONFIRMED") return (SalesErrors.CancellationRequiresConfirmedOrder, null);
        // A fully reversed unbilled shipment retains its audit row but no longer counts as shipped.
        // Billing history stays a blocker; reversal already refuses invoiced/returned lines.
        if (await db.SalesOrderLines.AnyAsync(line => line.OrderId == id && line.ShippedQuantity > 0, ct)
            || await db.CustomerInvoices.AnyAsync(invoice => invoice.OrderId == id, ct))
            return (SalesErrors.CancellationShipmentExists, null);
        var planNo = await productionOrders.FindSalesCancellationBlockAsync(id, ct);
        return planNo is null ? (null, null) : (SalesErrors.CancellationProductionPlan, planNo);
    }

    public async Task<OrderLineView> GetLineAsync(int id, int lineId, CancellationToken ct)
    {
        _ = user.EmployeeId;
        return await db.SalesOrderLines.AsNoTracking().Where(line => line.OrderId == id && line.OrderLineId == lineId)
            .Select(line => new OrderLineView(line.OrderLineId, line.OrderId, line.LineNo, line.ItemId, line.Quantity, line.UnitPrice, line.TaxRate))
            .SingleOrDefaultAsync(ct) ?? throw new ErpException(SalesErrors.LineNotFound);
    }
}

/// <summary>Current advisory cancellation result, with a stable reason code and the blocking plan when applicable.</summary>
public sealed record OrderCancellationEligibility(bool CanCancel, string? ReasonCode, string? PlanNo);
