using System.Net;
using System.Net.Http.Json;
using Erp.IntegrationTests.Infrastructure;
using Erp.Sales.Features.Orders;
using Erp.Shared.Commands;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Sales;

public sealed class SalesOrderTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const string Orders = "/api/sales-orders";
    private readonly HttpClient client = api.LoginAs(ErpRoles.Sales);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact, Trait("Rule", "CORE-3")]
    public async Task Deactivated_customer_cannot_receive_new_orders_but_keeps_existing_ones()
    {
        using var newCustomer = await client.PostAsJsonAsync(
            "/api/customers", new { CustomerName = "CORE-3 test customer", CustomerType = "INDIVIDUAL" }, Ct);
        Assert.Equal(HttpStatusCode.Created, newCustomer.StatusCode);
        var customer = await newCustomer.ReadAsync<Erp.Core.Features.Customers.CustomerDetails>();

        var input = (await NewOrderInputAsync()) with { CustomerId = customer.CustomerId };
        using var active = await client.PostAsJsonAsync(Orders, input, Ct);
        Assert.Equal(HttpStatusCode.Created, active.StatusCode);
        var existing = await active.ReadAsync<OrderHeader>();

        using var deactivated = await client.PostAsync($"/api/customers/{customer.CustomerId}/deactivate", null, Ct);
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);
        Assert.False((await deactivated.ReadAsync<Erp.Core.Features.Customers.CustomerDetails>()).IsActive);

        var next = (await NewOrderInputAsync()) with { CustomerId = customer.CustomerId };
        using var rejected = await client.PostAsJsonAsync(Orders, next, Ct);
        await rejected.AssertProblemAsync(HttpStatusCode.Conflict, "sales_customer_inactive");
        Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM sales.sales_order WHERE order_no=$1", next.OrderNo));
        using var historical = await client.GetAsync($"{Orders}/{existing.OrderId}", Ct);
        Assert.Equal(existing, await historical.ReadAsync<OrderHeader>());

        using var unknown = await client.PostAsJsonAsync(Orders, next with { CustomerId = int.MaxValue }, Ct);
        await unknown.AssertProblemAsync(HttpStatusCode.NotFound, "sales_customer_not_found");
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-1")]
    public async Task Orders_start_in_draft_and_empty_orders_cannot_be_confirmed()
    {
        var order = await NewOrderAsync();
        Assert.Equal("DRAFT", order.Status);
        Assert.Equal(2, await api.QueryAsync<int>("SELECT created_by FROM sales.sales_order WHERE order_id=$1", order.OrderId));
        using var noKey = await client.PostAsync($"{Orders}/{order.OrderId}/confirmation", null, Ct);
        await noKey.AssertProblemAsync(HttpStatusCode.BadRequest, "idempotency_key_required");
        using var empty = await ConfirmAsync(order.OrderId, language: "tr-TR");
        var problem = await empty.AssertProblemAsync(HttpStatusCode.Conflict, "empty_sales_order");
        Assert.Contains("en az bir satır", problem.GetProperty("title").GetString()!);
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-2"), Trait("Rule", "SAL-3")]
    public async Task Draft_lines_can_be_edited_but_confirmed_lines_are_final()
    {
        var order = await NewOrderAsync();
        var input = await EligibleLineAsync();
        var line = await AddAsync(order.OrderId, input);
        var replacement = await api.QueryAsync<int>("SELECT item_id FROM core.item WHERE is_active AND is_sellable AND item_id <> $1 ORDER BY item_id LIMIT 1", input.ItemId);
        using var edited = await client.PutAsJsonAsync($"{Orders}/{order.OrderId}/lines/{line.OrderLineId}", input with { Quantity = 2, ItemId = replacement }, Ct);
        var updated = await edited.ReadAsync<OrderLineView>();
        Assert.Equal(2m, updated.Quantity);
        Assert.Equal(replacement, updated.ItemId);
        Assert.Equal(replacement, await api.QueryAsync<int>("SELECT item_id FROM sales.sales_order_line WHERE order_line_id=$1", line.OrderLineId));
        var other = await NewOrderAsync();
        using var foreign = await client.PutAsJsonAsync($"{Orders}/{other.OrderId}/lines/{line.OrderLineId}", input, Ct);
        await foreign.AssertProblemAsync(HttpStatusCode.NotFound, "sales_order_line_not_found");

        var key = Guid.NewGuid();
        using var confirmed = await ConfirmAsync(order.OrderId, key);
        Assert.Equal("CONFIRMED", (await confirmed.ReadAsync<OrderHeader>()).Status);
        using var replay = await ConfirmAsync(order.OrderId, key);
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues(IdempotencyKey.ReplayedHeaderName)));
        Assert.Equal(await confirmed.ReadAsync<OrderHeader>(), await replay.ReadAsync<OrderHeader>());
        using var rejectEdit = await client.PutAsJsonAsync($"{Orders}/{order.OrderId}/lines/{line.OrderLineId}", input, Ct);
        await rejectEdit.AssertProblemAsync(HttpStatusCode.Conflict, "sales_order_not_draft");
        using var rejectDelete = await client.DeleteAsync($"{Orders}/{order.OrderId}/lines/{line.OrderLineId}", Ct);
        await rejectDelete.AssertProblemAsync(HttpStatusCode.Conflict, "sales_order_not_draft");
        using var rejectAdd = await client.PostAsJsonAsync($"{Orders}/{order.OrderId}/lines", input, Ct);
        await rejectAdd.AssertProblemAsync(HttpStatusCode.Conflict, "sales_order_not_draft");
        Assert.Equal(2m, await api.QueryAsync<decimal>("SELECT quantity FROM sales.sales_order_line WHERE order_line_id=$1", line.OrderLineId));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "CORE-6")]
    public async Task Whole_unit_lines_refuse_fractions_on_create_and_edit_without_changing_the_order()
    {
        var order = await NewOrderAsync();
        var piece = await api.QueryAsync<int>("SELECT item_id FROM core.item WHERE is_active AND is_sellable AND unit_code='PIECE' ORDER BY item_id LIMIT 1");
        var input = new OrderLineInput(piece, 1m, 50m, 20m);
        var fraction = input with { Quantity = 1.5m };
        using var refusedAdd = await client.PostAsJsonAsync($"{Orders}/{order.OrderId}/lines", fraction, Ct);
        await refusedAdd.AssertProblemAsync(HttpStatusCode.BadRequest, "fractional_quantity");
        Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM sales.sales_order_line WHERE order_id=$1", order.OrderId));

        var line = await AddAsync(order.OrderId, input);
        using var refusedEdit = await client.PutAsJsonAsync($"{Orders}/{order.OrderId}/lines/{line.OrderLineId}", fraction, Ct);
        await refusedEdit.AssertProblemAsync(HttpStatusCode.BadRequest, "fractional_quantity");
        Assert.Equal(1m, await api.QueryAsync<decimal>("SELECT quantity FROM sales.sales_order_line WHERE order_line_id=$1", line.OrderLineId));

        var fractionalItem = await api.QueryAsync<int>("""
            INSERT INTO core.item(item_code,item_name,category_code,unit_code,is_sellable,list_price)
            VALUES ($1,'Sales fractional test item','RAW_MATERIAL','M3',true,50) RETURNING item_id
            """, $"TEST-FRAC-{Guid.NewGuid():N}"[..20]);
        using var allowedEdit = await client.PutAsJsonAsync($"{Orders}/{order.OrderId}/lines/{line.OrderLineId}", fraction with { ItemId = fractionalItem }, Ct);
        Assert.Equal(1.5m, (await allowedEdit.ReadAsync<OrderLineView>()).Quantity);
        Assert.Equal(1.5m, await api.QueryAsync<decimal>("SELECT quantity FROM sales.sales_order_line WHERE order_line_id=$1", line.OrderLineId));

        var allowedAdd = await AddAsync(order.OrderId, fraction with { ItemId = fractionalItem });
        Assert.Equal(1.5m, allowedAdd.Quantity);
        using var confirmed = await ConfirmAsync(order.OrderId);
        Assert.Equal("CONFIRMED", (await confirmed.ReadAsync<OrderHeader>()).Status);
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-4")]
    public async Task Inactive_and_unsellable_items_are_rejected()
    {
        var order = await NewOrderAsync();
        var input = await EligibleLineAsync();
        var nonSellable = await api.QueryAsync<int>("SELECT item_id FROM core.item WHERE is_active AND NOT is_sellable ORDER BY item_id LIMIT 1");
        using var notSellable = await client.PostAsJsonAsync($"{Orders}/{order.OrderId}/lines", input with { ItemId = nonSellable }, Ct);
        await notSellable.AssertProblemAsync(HttpStatusCode.Conflict, "sales_item_not_sellable");
        var inactive = await api.QueryAsync<int>("""
            INSERT INTO core.item(item_code,item_name,category_code,unit_code,is_sellable,is_active,list_price)
            SELECT 'TEST-INACTIVE-SALES','Inactive test item',category_code,unit_code,true,false,list_price
            FROM core.item WHERE item_id=$1 RETURNING item_id
            """, input.ItemId);
        using var notActive = await client.PostAsJsonAsync($"{Orders}/{order.OrderId}/lines", input with { ItemId = inactive }, Ct);
        await notActive.AssertProblemAsync(HttpStatusCode.Conflict, "sales_item_inactive");
        Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM sales.sales_order_line WHERE order_id=$1", order.OrderId));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-1"), Trait("Rule", "SAL-3")]
    public async Task Concurrent_confirmation_and_last_line_removal_never_produce_an_empty_confirmed_order()
    {
        var order = await NewOrderAsync();
        var line = await AddAsync(order.OrderId, await EligibleLineAsync());
        var results = await Http.ParallelAsync(20, attempt => attempt % 2 == 0
            ? client.DeleteAsync($"{Orders}/{order.OrderId}/lines/{line.OrderLineId}", Ct)
            : ConfirmAsync(order.OrderId));
        try
        {
            Assert.Single(results, response => response.StatusCode == HttpStatusCode.OK);
            Assert.All(results, response => Assert.Contains(response.StatusCode,
                new[] { HttpStatusCode.OK, HttpStatusCode.Conflict, HttpStatusCode.NotFound }));
            var snapshot = await api.QueryAsync<string>("""
                SELECT status || ':' || (SELECT count(*) FROM sales.sales_order_line WHERE order_id=$1)
                FROM sales.sales_order WHERE order_id=$1
                """, order.OrderId);
            Assert.Contains(snapshot, new[] { "CONFIRMED:1", "DRAFT:0" });
        }
        finally
        {
            foreach (var result in results)
                result.Dispose();
        }
        await api.AssertConsistentAsync();
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData(ErpRoles.Purchasing, HttpStatusCode.Forbidden)]
    [InlineData(ErpRoles.Production, HttpStatusCode.Forbidden)]
    [InlineData(ErpRoles.HR, HttpStatusCode.Forbidden)]
    public async Task Unauthorized_clients_cannot_mutate_any_sales_order_endpoint(string? role, HttpStatusCode expected)
    {
        using var rejected = role is null ? api.Anonymous() : api.LoginAs(role);
        var order = await NewOrderAsync();
        var input = await EligibleLineAsync();
        var line = await AddAsync(order.OrderId, input);
        var deniedOrder = await NewOrderInputAsync();
        var lines = $"{Orders}/{order.OrderId}/lines";
        var item = $"{lines}/{line.OrderLineId}";
        var key = Guid.NewGuid();

        using var create = await rejected.PostAsJsonAsync(Orders, deniedOrder, Ct);
        using var add = await rejected.PostAsJsonAsync(lines, input, Ct);
        using var edit = await rejected.PutAsJsonAsync(item, input with { Quantity = 3m }, Ct);
        using var remove = await rejected.DeleteAsync(item, Ct);
        using var confirm = await rejected.PostWithKeyAsync($"{Orders}/{order.OrderId}/confirmation", new { }, key);
        Assert.All(new[] { create, add, edit, remove, confirm }, response => Assert.Equal(expected, response.StatusCode));

        using var read = await rejected.GetAsync($"{Orders}/{order.OrderId}", Ct);
        using var readLine = await rejected.GetAsync(item, Ct);
        var readStatus = role is null ? HttpStatusCode.Unauthorized : HttpStatusCode.OK;
        Assert.Equal(readStatus, read.StatusCode);
        Assert.Equal(readStatus, readLine.StatusCode);
        Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM sales.sales_order WHERE order_no=$1", deniedOrder.OrderNo));
        Assert.Equal("DRAFT", await api.QueryAsync<string>("SELECT status FROM sales.sales_order WHERE order_id=$1", order.OrderId));
        Assert.Equal(1L, await api.QueryAsync<long>("SELECT count(*) FROM sales.sales_order_line WHERE order_id=$1", order.OrderId));
        Assert.Equal(input.Quantity, await api.QueryAsync<decimal>("SELECT quantity FROM sales.sales_order_line WHERE order_line_id=$1", line.OrderLineId));
        Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM api.idempotency_key WHERE key=$1", key));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Admin_can_manage_orders_and_confirmation_replay_stores_once()
    {
        using var admin = api.LoginAs(ErpRoles.Admin);
        var draft = await NewOrderInputAsync();
        using var create = await admin.PostAsJsonAsync(Orders, draft, Ct);
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var order = await create.ReadAsync<OrderHeader>();
        Assert.Equal(1, await api.QueryAsync<int>("SELECT created_by FROM sales.sales_order WHERE order_id=$1", order.OrderId));
        var input = await EligibleLineAsync();
        using var add = await admin.PostAsJsonAsync($"{Orders}/{order.OrderId}/lines", input, Ct);
        Assert.Equal(HttpStatusCode.Created, add.StatusCode);
        var line = await add.ReadAsync<OrderLineView>();
        using var edit = await admin.PutAsJsonAsync($"{Orders}/{order.OrderId}/lines/{line.OrderLineId}", input with { Quantity = 2m }, Ct);
        Assert.Equal(2m, (await edit.ReadAsync<OrderLineView>()).Quantity);
        using var remove = await admin.DeleteAsync($"{Orders}/{order.OrderId}/lines/{line.OrderLineId}", Ct);
        Assert.Equal(HttpStatusCode.OK, remove.StatusCode);
        using var replace = await admin.PostAsJsonAsync($"{Orders}/{order.OrderId}/lines", input, Ct);
        Assert.Equal(HttpStatusCode.Created, replace.StatusCode);

        var key = Guid.NewGuid();
        var path = $"{Orders}/{order.OrderId}/confirmation";
        using var confirmed = await admin.PostWithKeyAsync(path, new { }, key);
        using var replay = await admin.PostWithKeyAsync(path, new { }, key);
        Assert.Equal("CONFIRMED", (await confirmed.ReadAsync<OrderHeader>()).Status);
        Assert.Equal(await confirmed.ReadAsync<OrderHeader>(), await replay.ReadAsync<OrderHeader>());
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues(IdempotencyKey.ReplayedHeaderName)));
        Assert.Equal(1L, await api.QueryAsync<long>("SELECT count(*) FROM api.idempotency_key WHERE key=$1 AND created_by=1", key));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "CORE-2"), Trait("Rule", "HR-9")]
    public async Task Inactive_sales_employee_cannot_create_a_new_order_with_an_existing_token()
    {
        var (user, sales) = await api.CreateUserAsync(ErpRoles.Sales);
        using var ownedClient = sales;
        using var signedIn = await sales.GetAsync("/api/auth/me", Ct);
        Assert.Equal(HttpStatusCode.OK, signedIn.StatusCode);

        // Simulate an HR suspension without leaving the two employment flags inconsistent.
        await api.ExecuteAsync("""
            WITH inactive AS (
                UPDATE core.employee SET is_active=false WHERE employee_id=$1 RETURNING employee_id
            )
            UPDATE hr.employment SET status='SUSPENDED'
            WHERE employee_id IN (SELECT employee_id FROM inactive)
            """, user.EmployeeId);
        var draft = await NewOrderInputAsync();
        using var blocked = await sales.PostAsJsonAsync(Orders, draft, Ct);
        await blocked.AssertProblemAsync(HttpStatusCode.Forbidden, "employee_not_active");
        Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM sales.sales_order WHERE order_no=$1", draft.OrderNo));
        await api.AssertConsistentAsync();
    }

    private async Task<OrderHeader> NewOrderAsync()
    {
        using var response = await client.PostAsJsonAsync(Orders, await NewOrderInputAsync(), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        return await response.ReadAsync<OrderHeader>();
    }

    private async Task<NewOrder> NewOrderInputAsync()
    {
        var customer = await api.QueryAsync<int>("SELECT customer_id FROM core.customer ORDER BY customer_id LIMIT 1");
        var orderNo = ("TEST-" + Guid.NewGuid().ToString("N"))[..24];
        return new NewOrder(orderNo, customer, new(2026, 12, 7), "TRY");
    }

    private async Task<OrderLineInput> EligibleLineAsync() => new(
        await api.QueryAsync<int>("SELECT item_id FROM core.item WHERE is_active AND is_sellable ORDER BY item_id LIMIT 1"),
        1m, 50m, 20m);

    private async Task<OrderLineView> AddAsync(int id, OrderLineInput input)
    {
        using var response = await client.PostAsJsonAsync($"{Orders}/{id}/lines", input, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        return await response.ReadAsync<OrderLineView>();
    }

    private Task<HttpResponseMessage> ConfirmAsync(int id, Guid? key = null, string? language = null) =>
        client.PostWithKeyAsync($"{Orders}/{id}/confirmation", new { }, key, language);
}
