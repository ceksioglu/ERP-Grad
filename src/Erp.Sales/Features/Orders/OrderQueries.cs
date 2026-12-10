using Erp.Sales.Data;
using Erp.Sales.Errors;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Sales.Features.Orders;

public sealed class OrderQueries(SalesDbContext db, ICurrentUser user)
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
        return await db.SalesOrders.AsNoTracking().AsSingleQuery().Where(order => order.OrderId == id)
            .Select(order => new OrderDetail(order.OrderId, order.OrderNo, order.CustomerId, order.OrderedOn,
                order.CurrencyCode, order.Status, order.SalesOrderLines.OrderBy(line => line.LineNo)
                    .Select(line => new OrderLineView(line.OrderLineId, line.OrderId, line.LineNo, line.ItemId,
                        line.Quantity, line.UnitPrice, line.TaxRate)).ToList()))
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
