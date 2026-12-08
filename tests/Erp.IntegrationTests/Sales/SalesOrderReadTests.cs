using System.Net;
using System.Net.Http.Json;
using Erp.IntegrationTests.Infrastructure;
using Erp.Sales.Features.Orders;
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

        using var initial = await production.GetAsync($"{Orders}?pageSize=2", Ct);
        Assert.Equal(HttpStatusCode.OK, initial.StatusCode);
        var first = await initial.ReadAsync<OrderPage>();
        Assert.Equal(new[] { newest, middle }, first.Items.ToArray());
        Assert.Equal(middle.OrderId, first.NextBeforeId);

        // A new insert between requests stays ahead of the cursor.
        await CreateAsync(sales);
        using var next = await production.GetAsync($"{Orders}?pageSize=2&beforeId={first.NextBeforeId}", Ct);
        var second = await next.ReadAsync<OrderPage>();
        Assert.Equal(oldest, second.Items[0]);
        Assert.All(second.Items, order => Assert.True(order.OrderId < middle.OrderId));

        using var empty = await production.GetAsync($"{Orders}?beforeId=1", Ct);
        var last = await empty.ReadAsync<OrderPage>();
        Assert.Empty(last.Items);
        Assert.Null(last.NextBeforeId);

        foreach (var query in new[] { "pageSize=0", "pageSize=101", "beforeId=0" })
        {
            using var invalid = await production.GetAsync($"{Orders}?{query}", Ct);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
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
        Assert.Equal(new[] { first, second }, result.Lines.ToArray());

        using var missing = await production.GetAsync($"{Orders}/{int.MaxValue}", Ct);
        await missing.AssertProblemAsync(HttpStatusCode.NotFound, "sales_order_not_found");
        using var anonymous = api.Anonymous();
        using var unauthenticatedDetail = await anonymous.GetAsync($"{Orders}/{order.OrderId}", Ct);
        using var unauthenticatedList = await anonymous.GetAsync(Orders, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticatedDetail.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticatedList.StatusCode);
    }

    private async Task<OrderHeader> CreateAsync(HttpClient client)
    {
        var customer = await api.QueryAsync<int>("SELECT customer_id FROM core.customer ORDER BY customer_id LIMIT 1");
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
