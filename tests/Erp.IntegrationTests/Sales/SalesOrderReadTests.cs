using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.IntegrationTests.Infrastructure;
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
