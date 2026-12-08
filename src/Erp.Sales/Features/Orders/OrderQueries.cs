using Erp.Sales.Data;
using Erp.Sales.Errors;
using Erp.Shared.Errors;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Sales.Features.Orders;

public sealed class OrderQueries(SalesDbContext db, ICurrentUser user)
{
    public async Task<OrderHeader> GetAsync(int id, CancellationToken ct)
    {
        _ = user.EmployeeId;
        return await db.SalesOrders.AsNoTracking().Where(order => order.OrderId == id)
            .Select(order => new OrderHeader(order.OrderId, order.OrderNo, order.CustomerId, order.OrderedOn, order.CurrencyCode, order.Status))
            .SingleOrDefaultAsync(ct) ?? throw new ErpException(SalesErrors.OrderNotFound);
    }

    public async Task<OrderLineView> GetLineAsync(int id, int lineId, CancellationToken ct)
    {
        _ = user.EmployeeId;
        return await db.SalesOrderLines.AsNoTracking().Where(line => line.OrderId == id && line.OrderLineId == lineId)
            .Select(line => new OrderLineView(line.OrderLineId, line.OrderId, line.LineNo, line.ItemId, line.Quantity, line.UnitPrice, line.TaxRate))
            .SingleOrDefaultAsync(ct) ?? throw new ErpException(SalesErrors.LineNotFound);
    }
}
