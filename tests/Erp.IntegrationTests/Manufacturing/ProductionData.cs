using Erp.Core.Features.Items;
using Erp.IntegrationTests.Infrastructure;
using Erp.Inventory.Features.Stock;
using Erp.Manufacturing.Features.Boms;
using Erp.Manufacturing.Features.Orders;
using Erp.Manufacturing.Features.Plans;

namespace Erp.IntegrationTests.Manufacturing;

/// <summary>Production test data, made through the API: an approved plan to make orders from, and stock to issue.</summary>
internal static class ProductionData
{
    /// <summary>What <see cref="ApprovedPlanAsync"/> made.</summary>
    public sealed record Factory(ItemDetails Table, ItemDetails Screws, ItemDetails Wood, int BomId, int PlanId, int LineId, int? SalesOrderLineId = null);

    /// <summary>
    /// A table made of half a pack of screws and 0.1 m3 of wood (10% scrap), cut and assembled; its BOM and routing are
    /// approved from January 2027, or from <paramref name="bomFrom"/>. An approved plan makes 10 tables from 1 to 10 February
    /// 2027, or for the first 10 days of a three-month plan from <paramref name="planFrom"/>. Each table can have its own
    /// serial number, or be measured in a unit that allows fractions. With <paramref name="sold"/>, the plan line makes
    /// them for a confirmed customer order line of that many tables.
    /// </summary>
    public static async Task<Factory> ApprovedPlanAsync(
        this ErpApi api, HttpClient admin, HttpClient production, bool serializedTables = false, string tableUnit = "PIECE", DateOnly? bomFrom = null,
        decimal? sold = null, DateOnly? planFrom = null)
    {
        var table = await admin.NewItemAsync(consumable: false, unit: tableUnit, serialized: serializedTables);
        var screws = await admin.NewItemAsync(manufacturable: false, purchasable: true, unit: "PACK");
        var wood = await admin.NewItemAsync(manufacturable: false, purchasable: true, unit: "M3");
        var bom = await production.NewBomAsync(table.ItemId, bomFrom ?? new DateOnly(2027, 1, 1));
        await (await production.AddLineAsync(bom.BomId, screws.ItemId, 0.5m)).ReadAsync<BomDetails>();
        await (await production.AddLineAsync(bom.BomId, wood.ItemId, 0.1m, 10)).ReadAsync<BomDetails>();
        await (await production.ApproveAsync(bom.BomId)).ReadAsync<BomDetails>();
        await production.RoutingAsync(table.ItemId, [await api.WorkCenterAsync("WC-KESIM"), await api.WorkCenterAsync("WC-MONTAJ")], approve: true);
        var plan = planFrom is { } from ? await production.NewPlanAsync(from, from.AddMonths(3).AddDays(-1)) : await production.NewPlanAsync();
        int? sale = sold is { } quantity ? await api.NewSalesOrderLineAsync(table.ItemId, quantity) : null;
        var line = (await (await production.AddPlanLineAsync(plan.PlanId, table.ItemId, 10, sale, planFrom, planFrom?.AddDays(9))).ReadAsync<PlanDetails>()).Lines.Single();
        await (await production.PostWithKeyAsync($"/api/production-plans/{plan.PlanId}/approve", new { })).ReadAsync<PlanDetails>();
        return new Factory(table, screws, wood, bom.BomId, plan.PlanId, line.PlanLineId, sale);
    }

    public static Task<HttpResponseMessage> CreateOrderAsync(this HttpClient production, int lineId, decimal quantity, DateOnly? start = null, int? responsible = null) =>
        production.PostWithKeyAsync("/api/production-orders", new NewOrderRequest(lineId, quantity, start, start?.AddDays(5), responsible));

    /// <summary>release, start, complete or cancel, on the given day or today.</summary>
    public static Task<HttpResponseMessage> OrderActionAsync(this HttpClient production, int orderId, string action, DateOnly? on = null) =>
        production.PostWithKeyAsync($"/api/production-orders/{orderId}/{action}", new OrderDateRequest(on));

    /// <summary>Issues material to the order on the given day, by default from DEPO-ANA (location 1).</summary>
    public static async Task<MaterialPosted> IssueAsync(this HttpClient production, int orderId, int itemId, decimal quantity, DateOnly on, int locationId = 1) =>
        await (await production.PostWithKeyAsync($"/api/production-orders/{orderId}/material-issues", new MaterialRequest(itemId, locationId, quantity, on)))
            .ReadAsync<MaterialPosted>();

    /// <summary>Receives finished goods from the order on the given day, by default into DEPO-ANA (location 1).</summary>
    public static async Task<ReceiptPosted> ReceiveAsync(this HttpClient production, int orderId, decimal quantity, DateOnly on, int locationId = 1) =>
        await (await production.PostWithKeyAsync($"/api/production-orders/{orderId}/receipts", new ReceiptRequest(locationId, quantity, on, null, null)))
            .ReadAsync<ReceiptPosted>();

    /// <summary>
    /// An order for some of the factory's tables, released and started on <paramref name="started"/> with all its material
    /// issued from DEPO-ANA, where enough screws and wood are counted on 1 October 2026 first.
    /// </summary>
    public static async Task<ProductionOrderDetails> StartedOrderAsync(this HttpClient production, Factory factory, decimal tables, DateOnly started)
    {
        await production.CountAsync(1, factory.Screws.ItemId, 10, new DateOnly(2026, 10, 1));
        await production.CountAsync(1, factory.Wood.ItemId, 2, new DateOnly(2026, 10, 1));
        var order = await (await production.CreateOrderAsync(factory.LineId, tables)).ReadAsync<ProductionOrderDetails>();
        await (await production.OrderActionAsync(order.ProductionOrderId, "release")).ReadAsync<ProductionOrderDetails>();
        await (await production.OrderActionAsync(order.ProductionOrderId, "start", started)).ReadAsync<ProductionOrderDetails>();
        await production.IssueAsync(order.ProductionOrderId, factory.Screws.ItemId, tables * 0.5m, started);
        await production.IssueAsync(order.ProductionOrderId, factory.Wood.ItemId, tables * 0.11m, started);
        return order;
    }

    /// <summary>Sets the stock of an item at a location by counting it, today unless a day is given.</summary>
    public static async Task CountAsync(this HttpClient production, int locationId, int itemId, decimal quantity, DateOnly? countedOn = null) =>
        await (await production.PostWithKeyAsync("/api/stock/adjustments", new StockCountRequest(locationId, itemId, quantity, countedOn, "Opening stock"))).ReadAsync<object>();

    public static Task<decimal> StockAsync(this ErpApi api, int locationId, int itemId) =>
        api.QueryAsync<decimal>("SELECT COALESCE((SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id = $1 AND item_id = $2), 0)", locationId, itemId);

    public static Task<int> WorkCenterAsync(this ErpApi api, string code) =>
        api.QueryAsync<int>("SELECT work_center_id FROM engineering.work_center WHERE work_center_code = $1", code);
}
