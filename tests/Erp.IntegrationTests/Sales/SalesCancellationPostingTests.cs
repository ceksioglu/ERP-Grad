using System.Net;
using System.Net.Http.Json;
using Erp.IntegrationTests.Infrastructure;
using Erp.IntegrationTests.Manufacturing;
using Erp.Sales.Features.Adjustments;
using Erp.Sales.Features.Invoices;
using Erp.Sales.Features.Orders;
using Erp.Shared.Commands;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Sales;

public sealed class SalesCancellationPostingTests(ErpApi api) : IClassFixture<ErpApi>
{
    private readonly HttpClient sales = api.LoginAs(ErpRoles.Sales);
    private readonly HttpClient production = api.LoginAs(ErpRoles.Production);
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact, Trait("Rule", "SAL-2")]
    public async Task Only_fully_reversed_unbilled_shipments_permit_cancellation_and_history_remains()
    {
        var sale = await NewSaleAsync();
        var first = await ShipmentApi.ShipAsync(sales, sale.OrderId, sale.LineId, sale.LocationId, 1, Today);
        var second = await ShipmentApi.ShipAsync(sales, sale.OrderId, sale.LineId, sale.LocationId, 2, Today);
        var pending = await ShipmentApi.PrepareAsync(sales, sale.OrderId, sale.LineId, sale.LocationId, 1);
        var route = $"/api/sales-orders/{sale.OrderId}/cancellation";
        var eligibility = $"/api/sales-orders/{sale.OrderId}/cancellation-eligibility";
        var shipmentCount = () => api.QueryAsync<long>("SELECT count(*) FROM sales.shipment WHERE order_line_id=$1", sale.LineId);
        var reversals = () => api.QueryAsync<long>("""
            SELECT count(*) FROM inventory.stock_movement r JOIN sales.shipment s ON s.movement_id=r.reverses_movement_id
            WHERE s.order_line_id=$1
            """, sale.LineId);

        using var live = await sales.PostWithKeyAsync(route, new { }, language: "en-US");
        var liveProblem = await live.AssertProblemAsync(HttpStatusCode.Conflict, "sales_cancellation_shipment_exists");
        Assert.Contains("unreversed shipment", liveProblem.GetProperty("title").GetString()!);
        await ReverseAsync(sale, first);
        Assert.Equal(new OrderCancellationEligibility(false, "sales_cancellation_shipment_exists", null),
            await sales.GetFromJsonAsync<OrderCancellationEligibility>(eligibility, Ct));
        using var partial = await sales.PostWithKeyAsync(route, new { }, language: "tr-TR");
        var partialProblem = await partial.AssertProblemAsync(HttpStatusCode.Conflict, "sales_cancellation_shipment_exists");
        Assert.Contains("ters kaydı yapılmamış", partialProblem.GetProperty("title").GetString()!);
        Assert.Equal(2m, await ShippedAsync(sale));
        Assert.Equal(2L, await shipmentCount());
        Assert.Equal(1L, await reversals());
        await ReverseAsync(sale, second);
        Assert.Equal(0m, await ShippedAsync(sale));
        Assert.Equal(2L, await shipmentCount());
        Assert.Equal(2L, await reversals());
        Assert.Equal(new OrderCancellationEligibility(true, null, null),
            await sales.GetFromJsonAsync<OrderCancellationEligibility>(eligibility, Ct));

        var key = Guid.NewGuid();
        using var cancel = await sales.PostWithKeyAsync(route, new { }, key);
        var cancelled = await cancel.ReadAsync<OrderHeader>();
        Assert.Equal("CANCELLED", cancelled.Status);
        using var replay = await sales.PostWithKeyAsync(route, new { }, key);
        Assert.Equal(cancelled, await replay.ReadAsync<OrderHeader>());
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues(IdempotencyKey.ReplayedHeaderName)));
        using var again = await sales.PostWithKeyAsync(route, new { });
        await again.AssertProblemAsync(HttpStatusCode.Conflict, "sales_cancellation_requires_confirmed_order");
        using var prepare = await sales.PostWithKeyAsync(ShipmentApi.Documents(sale.OrderId),
            new PrepareShipmentInput(sale.LineId, sale.LocationId, ShipmentApi.SeededSalesEmployee, 1));
        await prepare.AssertProblemAsync(HttpStatusCode.Conflict, "shipment_order_not_confirmed");
        using var complete = await ShipmentApi.CompleteAsync(sales, pending, 1, Today);
        await complete.AssertProblemAsync(HttpStatusCode.Conflict, "shipment_order_not_confirmed");
        var plan = await production.NewPlanAsync();
        using var planning = await production.AddPlanLineAsync(plan.PlanId, sale.ItemId, 1, sale.LineId);
        await planning.AssertProblemAsync(HttpStatusCode.Conflict, "sales_order_not_confirmed");
        Assert.Equal("CANCELLED", await api.QueryAsync<string>("SELECT status FROM sales.sales_order WHERE order_id=$1", sale.OrderId));
        Assert.Equal(0m, await api.PlannedForSaleAsync(sale.LineId));
        Assert.Equal(10m, await api.StockAsync(sale.LocationId, sale.ItemId));
        Assert.Equal(2L, await shipmentCount());
        Assert.Equal(2L, await reversals());
        Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM sales.customer_invoice WHERE order_id=$1", sale.OrderId));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-2")]
    public async Task Billing_and_return_history_do_not_make_an_order_cancellable()
    {
        var sale = await NewSaleAsync();
        var shipment = await ShipmentApi.ShipAsync(sales, sale.OrderId, sale.LineId, sale.LocationId, 1, Today);
        var route = $"/api/sales-orders/{sale.OrderId}/cancellation";
        using var invoiceResponse = await sales.PostWithKeyAsync($"/api/sales-orders/{sale.OrderId}/invoices",
            new InvoiceInput(No("I-"), Today, Today, [new(sale.LineId, 1m)]));
        var invoice = await invoiceResponse.ReadAsync<InvoiceView>();
        using var returned = await sales.PostWithKeyAsync($"/api/sales-orders/{sale.OrderId}/invoices/{invoice.InvoiceId}/returns",
            new CustomerReturnInput(No("CN-"), Today, "Billed item returned", [new(sale.LineId, sale.LocationId, 1m)]));
        Assert.Equal(HttpStatusCode.Created, returned.StatusCode);
        using var cannotReverse = await sales.PostWithKeyAsync($"/api/sales-orders/{sale.OrderId}/shipments/{shipment.ShipmentId}/reversal",
            new ShipmentReversalInput("Do not reverse a billed shipment"));
        await cannotReverse.AssertProblemAsync(HttpStatusCode.Conflict, "sales_shipment_already_billed");
        using var blocked = await sales.PostWithKeyAsync(route, new { });
        await blocked.AssertProblemAsync(HttpStatusCode.Conflict, "sales_cancellation_shipment_exists");
        Assert.Equal("CONFIRMED", await api.QueryAsync<string>("SELECT status FROM sales.sales_order WHERE order_id=$1", sale.OrderId));
        Assert.Equal(1m, await ShippedAsync(sale));
        Assert.Equal(10m, await api.StockAsync(sale.LocationId, sale.ItemId));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-2")]
    public async Task Only_sales_and_admin_can_cancel_and_unknown_or_draft_orders_are_refused()
    {
        var sale = await NewSaleAsync();
        var path = $"/api/sales-orders/{sale.OrderId}/cancellation";
        foreach (var role in new[] { ErpRoles.Production, ErpRoles.Purchasing, ErpRoles.HR })
        {
            using var client = api.LoginAs(role);
            using var denied = await client.PostWithKeyAsync(path, new { });
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }
        using var anonymous = await api.Anonymous().PostWithKeyAsync(path, new { });
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var missing = await sales.PostWithKeyAsync("/api/sales-orders/2147483647/cancellation", new { });
        await missing.AssertProblemAsync(HttpStatusCode.NotFound, "sales_order_not_found");
        var draft = await NewSaleAsync(confirm: false);
        using var draftCancel = await sales.PostWithKeyAsync($"/api/sales-orders/{draft.OrderId}/cancellation", new { });
        await draftCancel.AssertProblemAsync(HttpStatusCode.Conflict, "sales_cancellation_requires_confirmed_order");
        Assert.Equal("DRAFT", await api.QueryAsync<string>("SELECT status FROM sales.sales_order WHERE order_id=$1", draft.OrderId));
        using var admin = api.LoginAs(ErpRoles.Admin);
        using var allowed = await admin.PostWithKeyAsync(path, new { });
        Assert.Equal("CANCELLED", (await allowed.ReadAsync<OrderHeader>()).Status);
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-2")]
    public async Task Concurrent_cancellation_and_shipment_completion_cannot_both_succeed()
    {
        for (var pass = 0; pass < 6; pass++)
        {
            var sale = await NewSaleAsync();
            var document = await ShipmentApi.PrepareAsync(sales, sale.OrderId, sale.LineId, sale.LocationId, 1);
            var cancel = sales.PostWithKeyAsync($"/api/sales-orders/{sale.OrderId}/cancellation", new { });
            var ship = ShipmentApi.CompleteAsync(sales, document, 1, Today);
            await Task.WhenAll(cancel, ship);
            using var cancelled = await cancel;
            using var shipped = await ship;
            var status = await api.QueryAsync<string>("SELECT status FROM sales.sales_order WHERE order_id=$1", sale.OrderId);
            var stock = await api.StockAsync(sale.LocationId, sale.ItemId);
            if (cancelled.IsSuccessStatusCode)
            {
                await shipped.AssertProblemAsync(HttpStatusCode.Conflict, "shipment_order_not_confirmed");
                Assert.Equal(("CANCELLED", 0m, 10m), (status, await ShippedAsync(sale), stock));
            }
            else
            {
                Assert.Equal(HttpStatusCode.OK, shipped.StatusCode);
                await cancelled.AssertProblemAsync(HttpStatusCode.Conflict, "sales_cancellation_shipment_exists");
                Assert.Equal(("CONFIRMED", 1m, 9m), (status, await ShippedAsync(sale), stock));
            }
        }
        await api.AssertConsistentAsync();
    }

    private async Task<Sale> NewSaleAsync(bool confirm = true)
    {
        var customer = await api.QueryAsync<int>("SELECT customer_id FROM core.customer WHERE is_active ORDER BY customer_id LIMIT 1");
        var item = await api.QueryAsync<int>("SELECT item_id FROM core.item WHERE item_code='MM-0002'");
        using var orderResponse = await sales.PostAsJsonAsync("/api/sales-orders", new NewOrder(No("SO-"), customer, Today, "TRY"), Ct);
        var order = await orderResponse.ReadAsync<OrderHeader>();
        using var added = await sales.PostAsJsonAsync($"/api/sales-orders/{order.OrderId}/lines", new OrderLineInput(item, 5, 100, 20), Ct);
        var line = await added.ReadAsync<OrderLineView>();
        if (confirm)
        {
            using var confirmed = await sales.PostWithKeyAsync($"/api/sales-orders/{order.OrderId}/confirmation", new { });
            Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        }
        var location = await api.QueryAsync<int>("""
            INSERT INTO inventory.stock_location(location_code, location_name, location_type)
            VALUES ($1,'Cancellation test stock','STORE') RETURNING location_id
            """, No("L")[..10]);
        await api.ExecuteAsync("""
            INSERT INTO inventory.stock_movement(movement_type, location_id, item_id, quantity, moved_on, recorded_by, reason)
            VALUES ('ADJUSTMENT_IN',$1,$2,10,$3,2,'Cancellation test opening stock')
            """, location, item, Today);
        return new(order.OrderId, line.OrderLineId, item, location);
    }

    private async Task ReverseAsync(Sale sale, ShipmentDocumentView shipment)
    {
        using var reversed = await sales.PostWithKeyAsync($"/api/sales-orders/{sale.OrderId}/shipments/{shipment.ShipmentId}/reversal",
            new ShipmentReversalInput("Undo the unbilled shipment before cancellation"));
        Assert.Equal(HttpStatusCode.OK, reversed.StatusCode);
    }

    private Task<decimal> ShippedAsync(Sale sale) =>
        api.QueryAsync<decimal>("SELECT shipped_quantity FROM sales.sales_order_line WHERE order_line_id=$1", sale.LineId);

    private static string No(string prefix) => (prefix + Guid.NewGuid().ToString("N"))[..24];

    private sealed record Sale(int OrderId, int LineId, int ItemId, int LocationId);
}
