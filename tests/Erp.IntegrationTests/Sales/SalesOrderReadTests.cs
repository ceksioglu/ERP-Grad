using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.IntegrationTests.Infrastructure;
using Erp.Sales.Features.Invoices;
using Erp.Sales.Features.Orders;
using Erp.Shared.Queries;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Sales;

public sealed class SalesOrderReadTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const string Orders = "/api/sales-orders";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Order_list_has_stable_non_overlapping_pages_and_bounds()
    {
        using var sales = api.LoginAs(ErpRoles.Sales);
        using var production = api.LoginAs(ErpRoles.Production);
        var oldest = await CreateAsync(sales);
        var middle = await CreateAsync(sales);
        var newest = await CreateAsync(sales);

        using var initial = await production.GetAsync($"{Orders}?page=1&pageSize=2", Ct);
        Assert.Equal(HttpStatusCode.OK, initial.StatusCode);
        var first = await initial.ReadAsync<Paged<OrderHeader>>();
        Assert.Equal(new[] { newest, middle }, first.Items.ToArray());
        Assert.Equal(1, first.Page);
        Assert.Equal(2, first.PageSize);
        Assert.True(first.Total >= 3);

        using var next = await production.GetAsync($"{Orders}?page=2&pageSize=2", Ct);
        Assert.Equal(HttpStatusCode.OK, next.StatusCode);
        var second = await next.ReadAsync<Paged<OrderHeader>>();
        Assert.Equal(2, second.Page);
        Assert.Equal(2, second.PageSize);
        Assert.Equal(first.Total, second.Total);
        Assert.Equal(oldest, second.Items[0]);
        Assert.All(second.Items, order => Assert.True(order.OrderId < middle.OrderId));

        using var defaults = await production.GetAsync(Orders, Ct);
        var defaultPage = await defaults.ReadAsync<Paged<OrderHeader>>();
        Assert.Equal(1, defaultPage.Page);
        Assert.Equal(50, defaultPage.PageSize);
        Assert.Equal(first.Total, defaultPage.Total);

        using var wide = await production.GetAsync($"{Orders}?pageSize=150", Ct);
        Assert.Equal(HttpStatusCode.OK, wide.StatusCode);
        Assert.Equal(150, (await wide.ReadAsync<Paged<OrderHeader>>()).PageSize);

        using var empty = await production.GetAsync($"{Orders}?page=100000", Ct);
        var last = await empty.ReadAsync<Paged<OrderHeader>>();
        Assert.Empty(last.Items);
        Assert.Equal(first.Total, last.Total);

        foreach (var query in new[] { "pageSize=0", "pageSize=201", "page=0" })
        {
            using var invalid = await production.GetAsync($"{Orders}?{query}", Ct);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }

        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Order_detail_reloads_authoritative_shipped_remaining_and_billable_quantities()
    {
        using var sales = api.LoginAs(ErpRoles.Sales);
        using var reader = api.LoginAs(ErpRoles.Production);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var (item, location) = (await api.QueryAsync<int>("SELECT item_id FROM core.item WHERE is_active AND is_sellable AND NOT is_serialized AND unit_code = 'PIECE' ORDER BY item_id LIMIT 1"), 1);
        var order = await CreateAsync(sales);
        await api.ExecuteAsync("""
            INSERT INTO inventory.stock_movement
            (movement_type, location_id, item_id, quantity, moved_on, recorded_by, reason)
            VALUES ('ADJUSTMENT_IN',$1,$2,5,$3,2,'Order line progress test')
            """, location, item, today);
        var line = await AddAsync(sales, order.OrderId, new OrderLineInput(item, 3m, 100m, 20m));
        await AssertProgressAsync(0, 3, 0, false);
        (await sales.PostWithKeyAsync($"{Orders}/{order.OrderId}/confirmation", new { })).EnsureSuccessStatusCode();
        await AssertProgressAsync(0, 3, 0, true);
        using var shipment = await sales.PostWithKeyAsync($"{Orders}/{order.OrderId}/shipments",
            new ShipmentInput(line.OrderLineId, location, 1m, today));
        Assert.Equal(HttpStatusCode.Created, shipment.StatusCode);
        await AssertProgressAsync(1, 2, 1, true);
        using var invoice = await sales.PostWithKeyAsync($"{Orders}/{order.OrderId}/invoices",
            new InvoiceInput("PRG-" + Guid.NewGuid().ToString("N")[..16], today, today, [new(line.OrderLineId, 1m)]));
        Assert.Equal(HttpStatusCode.Created, invoice.StatusCode);
        Assert.Equal(120m, (await invoice.ReadAsync<InvoiceView>()).TotalAmount);
        await AssertProgressAsync(1, 2, 0, true);
        using var complete = await sales.PostWithKeyAsync($"{Orders}/{order.OrderId}/shipments",
            new ShipmentInput(line.OrderLineId, location, 2m, today));
        Assert.Equal(HttpStatusCode.Created, complete.StatusCode);
        await AssertProgressAsync(3, 0, 2, false);
        Assert.Equal(2L, await api.QueryAsync<long>("SELECT count(*) FROM sales.shipment WHERE order_line_id=$1", line.OrderLineId));
        Assert.Equal(3m, await api.QueryAsync<decimal>("SELECT shipped_quantity FROM sales.sales_order_line WHERE order_line_id=$1", line.OrderLineId));
        Assert.Equal(1m, await api.QueryAsync<decimal>("SELECT invoiced_quantity FROM sales.sales_order_line WHERE order_line_id=$1", line.OrderLineId));
        await api.AssertConsistentAsync();

        async Task AssertProgressAsync(decimal shipped, decimal left, decimal billable, bool canShip)
        {
            using var response = await reader.GetAsync($"{Orders}/{order.OrderId}", Ct);
            response.EnsureSuccessStatusCode();
            var lineView = Assert.Single((await response.ReadAsync<OrderDetail>()).Lines);
            Assert.Equal(line.OrderLineId, lineView.OrderLineId);
            Assert.Equal(new OrderLineProgress(3m, shipped, left, billable, canShip, billable > 0, false, today, today),
                lineView.Progress);
        }
    }

    [Fact]
    public async Task Reversed_posting_is_excluded_from_remaining_invoiceable_quantity()
    {
        using var sales = api.LoginAs(ErpRoles.Sales);
        using var reader = api.LoginAs(ErpRoles.Production);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var item = await api.QueryAsync<int>(
            "SELECT item_id FROM core.item WHERE is_active AND is_sellable AND NOT is_serialized AND unit_code='PIECE' ORDER BY item_id LIMIT 1");
        var location = await api.QueryAsync<int>(
            "INSERT INTO inventory.stock_location(location_code, location_name, location_type) VALUES ($1,'Read-only progress fixture','STORE') RETURNING location_id",
            Guid.NewGuid().ToString("N")[..10]);
        await api.ExecuteAsync("""
            INSERT INTO inventory.stock_movement(movement_type,location_id,item_id,quantity,moved_on,recorded_by,reason)
            VALUES ('ADJUSTMENT_IN',$1,$2,5,$3,2,'Progress reversal fixture stock')
            """, location, item, today);
        var order = await CreateAsync(sales);
        var line = await AddAsync(sales, order.OrderId, new OrderLineInput(item, 3m, 100m, 20m));
        var route = $"{Orders}/{order.OrderId}";
        using var confirm = await sales.PostWithKeyAsync(route + "/confirmation", new { });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        using var first = await sales.PostWithKeyAsync(route + "/shipments", new ShipmentInput(line.OrderLineId, location, 1m, today));
        using var second = await sales.PostWithKeyAsync(route + "/shipments", new ShipmentInput(line.OrderLineId, location, 1m, today));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        var reversed = await second.ReadAsync<ShipmentView>();

        using var billed = await sales.PostWithKeyAsync(route + "/invoices", NewInvoice());
        Assert.Equal(HttpStatusCode.Created, billed.StatusCode);
        Assert.Equal(new OrderLineProgress(3m, 2m, 1m, 1m, true, true, false, today, today), await ReadAsync());

        // Sale reversal is not a release feature. Seed the canonical inventory reversal record
        // directly, to check that the read-model and invoice write use the same live evidence.
        await api.ExecuteAsync("""
            INSERT INTO inventory.stock_movement
            (movement_type,location_id,item_id,quantity,moved_on,recorded_by,reason,reverses_movement_id)
            VALUES ('REVERSAL_IN',$1,$2,1,$3,2,'Progress reversal fixture',$4)
            """, location, item, today, reversed.MovementId);

        try
        {
            // Before reconciling the fixture's stored counter, verify stale shipment totals
            // cannot make a reversed unit available for billing.
            Assert.Equal(new OrderLineProgress(3m, 2m, 1m, 0m, true, false, false, today, today), await ReadAsync());
            using var refused = await sales.PostWithKeyAsync(route + "/invoices", NewInvoice());
            await refused.AssertProblemAsync(HttpStatusCode.Conflict, "sales_invoice_over_shipped");
        }
        finally
        {
            // Restore the fixture to the normal accounting invariant for the shared class DB.
            await api.ExecuteAsync("UPDATE sales.sales_order_line SET shipped_quantity = shipped_quantity - 1 WHERE order_line_id=$1",
                line.OrderLineId);
        }
        Assert.Equal(new OrderLineProgress(3m, 1m, 2m, 0m, true, false, false, today, today), await ReadAsync());
        await api.AssertConsistentAsync();
        Assert.Equal(1L, await api.QueryAsync<long>("SELECT count(*) FROM sales.customer_invoice WHERE order_id=$1", order.OrderId));
        Assert.Equal(1m, await api.QueryAsync<decimal>("SELECT invoiced_quantity FROM sales.sales_order_line WHERE order_line_id=$1", line.OrderLineId));

        InvoiceInput NewInvoice() =>
            new("PRG-" + Guid.NewGuid().ToString("N")[..16], today, today, [new(line.OrderLineId, 1m)]);

        async Task<OrderLineProgress> ReadAsync()
        {
            using var response = await reader.GetAsync(route, Ct);
            response.EnsureSuccessStatusCode();
            return Assert.IsType<OrderLineProgress>(Assert.Single((await response.ReadAsync<OrderDetail>()).Lines).Progress);
        }
    }

    [Fact]
    public async Task Serialized_line_reports_open_quantity_without_enabling_standard_shipment()
    {
        using var sales = api.LoginAs(ErpRoles.Sales);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var item = await api.QueryAsync<int>(
            "SELECT item_id FROM core.item WHERE is_active AND is_sellable AND is_serialized ORDER BY item_id LIMIT 1");
        var order = await CreateAsync(sales);
        var line = await AddAsync(sales, order.OrderId, new OrderLineInput(item, 1m, 100m, 20m));
        var route = $"{Orders}/{order.OrderId}";
        using var confirm = await sales.PostWithKeyAsync(route + "/confirmation", new { });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        using var detail = await sales.GetAsync(route, Ct);
        detail.EnsureSuccessStatusCode();
        var progress = Assert.Single((await detail.ReadAsync<OrderDetail>()).Lines).Progress;
        Assert.Equal(new OrderLineProgress(1m, 0m, 1m, 0m, false, false, true, today, today), progress);

        using var attempt = await sales.PostWithKeyAsync(route + "/shipments", new ShipmentInput(line.OrderLineId, 1, 1m, today));
        await attempt.AssertProblemAsync(HttpStatusCode.Conflict, "serialized_shipment_unavailable");
        Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM sales.shipment WHERE order_line_id=$1", line.OrderLineId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Detail_preserves_the_header_and_returns_only_its_own_ordered_lines()
    {
        using var sales = api.LoginAs(ErpRoles.Sales);
        using var production = api.LoginAs(ErpRoles.Production);
        var order = await CreateAsync(sales);
        var another = await CreateAsync(sales);
        var itemId = await api.QueryAsync<int>(
            "SELECT item_id FROM core.item WHERE is_active AND is_sellable ORDER BY item_id LIMIT 1");
        var input = new OrderLineInput(itemId, 1m, 50m, 20m);

        using var noLines = await production.GetAsync($"{Orders}/{order.OrderId}", Ct);
        Assert.Empty((await noLines.ReadAsync<OrderDetail>()).Lines);
        var first = await AddAsync(sales, order.OrderId, input);
        await AddAsync(sales, another.OrderId, input);
        var second = await AddAsync(sales, order.OrderId, input with { Quantity = 2m });

        using var detail = await production.GetAsync($"{Orders}/{order.OrderId}", Ct);
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        var result = await detail.ReadAsync<OrderDetail>();
        Assert.Equal(order, new OrderHeader(result.OrderId, result.OrderNo, result.CustomerId,
            result.OrderedOn, result.CurrencyCode, result.Status));
        Assert.Equal(new[] { first, second }, result.Lines.Select(row => row with { Progress = null }).ToArray());

        foreach (var (language, label) in new[] { ("en-US", "Draft"), ("tr-TR", "Taslak") })
        {
            using var detailRequest = new HttpRequestMessage(HttpMethod.Get, $"{Orders}/{order.OrderId}");
            detailRequest.Headers.Add("Accept-Language", language);
            using var localized = await production.SendAsync(detailRequest, Ct);
            Assert.Equal(HttpStatusCode.OK, localized.StatusCode);
            var localizedOrder = await localized.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: Ct);
            Assert.Equal("DRAFT", localizedOrder.GetProperty("status").GetString());
            Assert.Equal(label, localizedOrder.GetProperty("statusLabel").GetString());

            using var listRequest = new HttpRequestMessage(HttpMethod.Get, Orders);
            listRequest.Headers.Add("Accept-Language", language);
            using var localizedList = await production.SendAsync(listRequest, Ct);
            Assert.Equal(HttpStatusCode.OK, localizedList.StatusCode);
            var list = await localizedList.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: Ct);
            var header = Assert.Single(list.GetProperty("items").EnumerateArray(),
                item => item.GetProperty("orderId").GetInt32() == order.OrderId);
            Assert.Equal("DRAFT", header.GetProperty("status").GetString());
            Assert.Equal(label, header.GetProperty("statusLabel").GetString());
        }

        using var missing = await production.GetAsync($"{Orders}/{int.MaxValue}", Ct);
        await missing.AssertProblemAsync(HttpStatusCode.NotFound, "sales_order_not_found");
        using var anonymous = api.Anonymous();
        using var unauthenticatedDetail = await anonymous.GetAsync($"{Orders}/{order.OrderId}", Ct);
        using var unauthenticatedList = await anonymous.GetAsync(Orders, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticatedDetail.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticatedList.StatusCode);
        await api.AssertConsistentAsync();
    }

    private async Task<OrderHeader> CreateAsync(HttpClient client)
    {
        var customer = await api.QueryAsync<int>("SELECT customer_id FROM core.customer WHERE is_active ORDER BY customer_id LIMIT 1");
        var input = new NewOrder(("READ-" + Guid.NewGuid().ToString("N"))[..24], customer, new(2026, 12, 7), "TRY");
        using var response = await client.PostAsJsonAsync(Orders, input, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadAsync<OrderHeader>();
    }

    private static async Task<OrderLineView> AddAsync(HttpClient client, int orderId, OrderLineInput input)
    {
        using var response = await client.PostAsJsonAsync($"{Orders}/{orderId}/lines", input, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadAsync<OrderLineView>();
    }
}
