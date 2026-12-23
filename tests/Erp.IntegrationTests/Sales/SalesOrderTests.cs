using System.Net;
using System.Net.Http.Json;
using Erp.IntegrationTests.Infrastructure;
using Erp.Sales.Features.Orders;
using Erp.Shared.Commands;
using Erp.Shared.Users;
using Npgsql;

namespace Erp.IntegrationTests.Sales;

public sealed class SalesOrderTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const string Orders = "/api/sales-orders";
    private readonly HttpClient client = api.LoginAs(ErpRoles.Sales);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("en-US", "already in use")]
    [InlineData("tr-TR", "zaten kullanılıyor")]
    public async Task Duplicate_order_number_returns_localized_conflict_and_keeps_one_sql_record(string language, string titleText)
    {
        var input = await NewOrderInputAsync();
        using var first = await client.PostAsJsonAsync(Orders, input, Ct);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        using var retry = new HttpRequestMessage(HttpMethod.Post, Orders) { Content = JsonContent.Create(input) };
        retry.Headers.AcceptLanguage.ParseAdd(language);
        using var duplicate = await client.SendAsync(retry, Ct);
        var problem = await duplicate.AssertProblemAsync(HttpStatusCode.Conflict, "sales_order_no_taken");
        Assert.Contains(titleText, problem.GetProperty("title").GetString()!);
        Assert.Equal(1L, await api.QueryAsync<long>("SELECT count(*) FROM sales.sales_order WHERE order_no=$1", input.OrderNo));
        await api.AssertConsistentAsync();
    }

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

    [Fact, Trait("Rule", "CORE-3")]
    public async Task Draft_customer_must_be_active_when_confirmed_and_retirement_preserves_history()
    {
        using var created = await client.PostAsJsonAsync("/api/customers", new { CustomerName = "Draft customer retirement", CustomerType = "INDIVIDUAL" }, Ct);
        var customer = await created.ReadAsync<Erp.Core.Features.Customers.CustomerDetails>();
        using var response = await client.PostAsJsonAsync(Orders, (await NewOrderInputAsync()) with { CustomerId = customer.CustomerId }, Ct);
        var draft = await response.ReadAsync<OrderHeader>();
        await AddAsync(draft.OrderId, await EligibleLineAsync());
        using var retired = await client.PostAsync($"/api/customers/{customer.CustomerId}/deactivate", null, Ct);
        Assert.Equal(HttpStatusCode.OK, retired.StatusCode);
        using var refused = await ConfirmAsync(draft.OrderId);
        await refused.AssertProblemAsync(HttpStatusCode.Conflict, "sales_customer_inactive");
        Assert.Equal("DRAFT", await api.QueryAsync<string>("SELECT status FROM sales.sales_order WHERE order_id=$1", draft.OrderId));
        using var reactivated = await client.PostAsync($"/api/customers/{customer.CustomerId}/activate", null, Ct);
        Assert.Equal(HttpStatusCode.OK, reactivated.StatusCode);
        using var confirmed = await ConfirmAsync(draft.OrderId);
        Assert.Equal("CONFIRMED", (await confirmed.ReadAsync<OrderHeader>()).Status);
        using var retiredAgain = await client.PostAsync($"/api/customers/{customer.CustomerId}/deactivate", null, Ct);
        Assert.Equal(HttpStatusCode.OK, retiredAgain.StatusCode);
        Assert.Equal("CONFIRMED", await api.QueryAsync<string>("SELECT status FROM sales.sales_order WHERE order_id=$1", draft.OrderId));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "CORE-3")]
    public async Task Confirmation_waits_for_a_customer_retirement_and_then_refuses_it()
    {
        using var created = await client.PostAsJsonAsync("/api/customers", new { CustomerName = "Concurrent draft retirement", CustomerType = "INDIVIDUAL" }, Ct);
        var customer = await created.ReadAsync<Erp.Core.Features.Customers.CustomerDetails>();
        using var response = await client.PostAsJsonAsync(Orders, (await NewOrderInputAsync()) with { CustomerId = customer.CustomerId }, Ct);
        var draft = await response.ReadAsync<OrderHeader>();
        await AddAsync(draft.OrderId, await EligibleLineAsync());

        // Reproduce the customer update's lock and uncommitted inactive flag; confirmation must wait and read the committed flag.
        await using var connection = new NpgsqlConnection(api.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var retirement = await connection.BeginTransactionAsync(Ct);
        await using (var command = new NpgsqlCommand("UPDATE core.customer SET is_active=false WHERE customer_id=$1", connection, retirement))
        {
            command.Parameters.Add(new NpgsqlParameter { Value = customer.CustomerId });
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }
        var confirming = ConfirmAsync(draft.OrderId);
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (await api.QueryAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname=current_database() AND wait_event_type='Lock'") < 1)
        {
            Assert.False(confirming.IsCompleted || DateTime.UtcNow > deadline, "Confirmation didn't wait for the customer retirement.");
            await Task.Delay(20, Ct);
        }
        await retirement.CommitAsync(Ct);
        using var refused = await confirming;
        await refused.AssertProblemAsync(HttpStatusCode.Conflict, "sales_customer_inactive");
        Assert.Equal("DRAFT", await api.QueryAsync<string>("SELECT status FROM sales.sales_order WHERE order_id=$1", draft.OrderId));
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

    [Theory]
    [InlineData("unitPrice", true)]
    [InlineData("unitPrice", false)]
    [InlineData("taxRate", true)]
    [InlineData("taxRate", false)]
    [Trait("Rule", "SAL-2")]
    public async Task New_and_edited_order_lines_require_explicit_price_and_tax(string field, bool omit)
    {
        var order = await NewOrderAsync();
        var input = await EligibleLineAsync();
        var body = new Dictionary<string, object?>
        {
            ["itemId"] = input.ItemId, ["quantity"] = input.Quantity,
            ["unitPrice"] = input.UnitPrice, ["taxRate"] = input.TaxRate,
        };
        if (omit) body.Remove(field);
        else body[field] = null;
        using var add = await client.PostAsJsonAsync($"{Orders}/{order.OrderId}/lines", body, Ct);
        var addProblem = await add.AssertProblemAsync(HttpStatusCode.BadRequest, "invalid_request");
        Assert.True(addProblem.GetProperty("errors").TryGetProperty(field, out _));
        Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM sales.sales_order_line WHERE order_id=$1", order.OrderId));
        var line = await AddAsync(order.OrderId, input);
        using var edit = await client.PutAsJsonAsync($"{Orders}/{order.OrderId}/lines/{line.OrderLineId}", body, Ct);
        var editProblem = await edit.AssertProblemAsync(HttpStatusCode.BadRequest, "invalid_request");
        Assert.True(editProblem.GetProperty("errors").TryGetProperty(field, out _));
        Assert.Equal(50m, await api.QueryAsync<decimal>("SELECT unit_price FROM sales.sales_order_line WHERE order_line_id=$1", line.OrderLineId));
        Assert.Equal(20m, await api.QueryAsync<decimal>("SELECT tax_rate FROM sales.sales_order_line WHERE order_line_id=$1", line.OrderLineId));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-2")]
    public async Task Explicit_zero_price_and_tax_remain_valid_for_new_and_edited_lines()
    {
        var order = await NewOrderAsync();
        var input = await EligibleLineAsync();
        var added = await AddAsync(order.OrderId, input with { UnitPrice = 0, TaxRate = 0 });
        Assert.Equal((0m, 0m), (added.UnitPrice, added.TaxRate));
        var original = await AddAsync(order.OrderId, input);
        using var edited = await client.PutAsJsonAsync($"{Orders}/{order.OrderId}/lines/{original.OrderLineId}", input with { UnitPrice = 0, TaxRate = 0 }, Ct);
        var updated = await edited.ReadAsync<OrderLineView>();
        Assert.Equal((0m, 0m), (updated.UnitPrice, updated.TaxRate));
        Assert.Equal(0m, await api.QueryAsync<decimal>("SELECT unit_price FROM sales.sales_order_line WHERE order_line_id=$1", original.OrderLineId));
        Assert.Equal(0m, await api.QueryAsync<decimal>("SELECT tax_rate FROM sales.sales_order_line WHERE order_line_id=$1", original.OrderLineId));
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

    [Fact]
    public async Task Retired_direct_shipment_route_rejects_without_posting_or_accepting_a_write_key()
    {
        var (order, input, item) = await ShipmentScenarioAsync(quantity: 5m, openingStock: 10m);
        using var confirmation = await ConfirmAsync(order.OrderId);
        Assert.Equal(HttpStatusCode.OK, confirmation.StatusCode);
        var path = $"{Orders}/{order.OrderId}/shipments";
        var key = Guid.NewGuid();
        using var keyed = await client.PostWithKeyAsync(path, input, key);
        await keyed.AssertProblemAsync(HttpStatusCode.Conflict, "sales_shipment_document_required");
        using var withoutKey = await client.PostAsJsonAsync(path, input, Ct);
        await withoutKey.AssertProblemAsync(HttpStatusCode.Conflict, "sales_shipment_document_required");
        Assert.Equal(10m, await api.QueryAsync<decimal>(
            "SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id=$1 AND item_id=$2", input.LocationId, item));
        Assert.Equal(0m, await api.QueryAsync<decimal>(
            "SELECT shipped_quantity FROM sales.sales_order_line WHERE order_line_id=$1", input.OrderLineId));
        Assert.Equal(0L, await api.QueryAsync<long>(
            "SELECT count(*) FROM sales.shipment WHERE order_line_id=$1", input.OrderLineId));
        Assert.Equal(0L, await api.QueryAsync<long>(
            "SELECT count(*) FROM sales.shipment_document WHERE order_id=$1", order.OrderId));
        Assert.Equal(0L, await api.QueryAsync<long>(
            "SELECT count(*) FROM inventory.stock_movement WHERE location_id=$1 AND movement_type='SALE_ISSUE'", input.LocationId));
        Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM api.idempotency_key WHERE key=$1", key));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-6"), Trait("Rule", "SAL-8")]
    public async Task Shipment_replays_move_stock_once_and_keep_the_original_document()
    {
        var (order, input, item) = await ShipmentScenarioAsync(quantity: 5m, openingStock: 10m);
        using var draft = await client.PostWithKeyAsync(ShipmentApi.Documents(order.OrderId),
            new PrepareShipmentInput(input.OrderLineId, input.LocationId, ShipmentApi.SeededSalesEmployee, input.Quantity));
        await draft.AssertProblemAsync(HttpStatusCode.Conflict, "shipment_order_not_confirmed");
        using var confirmation = await ConfirmAsync(order.OrderId);
        Assert.Equal(HttpStatusCode.OK, confirmation.StatusCode);

        var document = await ShipmentApi.PrepareAsync(client, order.OrderId, input.OrderLineId, input.LocationId, input.Quantity);
        var key = Guid.NewGuid();
        var parallel = await Task.WhenAll(Enumerable.Range(0, 4)
            .Select(_ => ShipmentApi.CompleteAsync(client, document, input.Quantity, input.ShippedOn, key)));
        int? shipmentId = null;
        foreach (var response in parallel)
        {
            using (response)
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                var actual = await response.ReadAsync<ShipmentDocumentView>();
                shipmentId ??= actual.ShipmentId;
                Assert.NotNull(shipmentId);
                Assert.Equal(shipmentId, actual.ShipmentId);
                Assert.Equal(document.DocumentId, actual.DocumentId);
                Assert.Equal(document.ShipmentNumber, actual.ShipmentNumber);
            }
        }
        using var replay = await ShipmentApi.CompleteAsync(client, document, input.Quantity, input.ShippedOn, key);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(shipmentId, (await replay.ReadAsync<ShipmentDocumentView>()).ShipmentId);
        Assert.True(replay.Headers.Contains(IdempotencyKey.ReplayedHeaderName));

        Assert.Equal(8m, await api.QueryAsync<decimal>(
            "SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id=$1 AND item_id=$2", input.LocationId, item));
        Assert.Equal(2m, await api.QueryAsync<decimal>(
            "SELECT shipped_quantity FROM sales.sales_order_line WHERE order_line_id=$1", input.OrderLineId));
        Assert.Equal(1L, await api.QueryAsync<long>(
            "SELECT count(*) FROM sales.shipment WHERE order_line_id=$1", input.OrderLineId));
        Assert.Equal(1L, await api.QueryAsync<long>(
            "SELECT count(*) FROM inventory.stock_movement WHERE location_id=$1 AND movement_type='SALE_ISSUE'", input.LocationId));
        Assert.Equal(1L, await api.QueryAsync<long>("SELECT count(*) FROM api.idempotency_key WHERE key=$1", key));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Shipment_with_insufficient_stock_leaves_the_order_and_stock_unchanged()
    {
        var (order, input, item) = await ShipmentScenarioAsync(quantity: 5m, openingStock: 1m);
        using var confirmation = await ConfirmAsync(order.OrderId);
        Assert.Equal(HttpStatusCode.OK, confirmation.StatusCode);
        var key = Guid.NewGuid();
        var document = await ShipmentApi.PrepareAsync(client, order.OrderId, input.OrderLineId, input.LocationId, input.Quantity);
        using var response = await ShipmentApi.CompleteAsync(client, document, input.Quantity, input.ShippedOn, key);
        await response.AssertProblemAsync(HttpStatusCode.Conflict, "insufficient_stock");
        Assert.Equal(1m, await api.QueryAsync<decimal>(
            "SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id=$1 AND item_id=$2", input.LocationId, item));
        Assert.Equal(0m, await api.QueryAsync<decimal>(
            "SELECT shipped_quantity FROM sales.sales_order_line WHERE order_line_id=$1", input.OrderLineId));
        Assert.Equal(0L, await api.QueryAsync<long>(
            "SELECT count(*) FROM sales.shipment WHERE order_line_id=$1", input.OrderLineId));
        Assert.Equal(0L, await api.QueryAsync<long>(
            "SELECT count(*) FROM inventory.stock_movement WHERE location_id=$1 AND movement_type='SALE_ISSUE'", input.LocationId));
        Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM api.idempotency_key WHERE key=$1", key));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-6"), Trait("Rule", "CORE-6")]
    public async Task Shared_stock_rules_reject_fractional_shipments_and_today_is_required()
    {
        var (order, input, item) = await ShipmentScenarioAsync(quantity: 5m, openingStock: 10m);
        using var confirmation = await ConfirmAsync(order.OrderId);
        Assert.Equal(HttpStatusCode.OK, confirmation.StatusCode);
        var document = await ShipmentApi.PrepareAsync(client, order.OrderId, input.OrderLineId, input.LocationId, input.Quantity);
        using var fractional = await ShipmentApi.CompleteAsync(client, document, 1.5m, input.ShippedOn);
        await fractional.AssertProblemAsync(HttpStatusCode.BadRequest, "fractional_quantity");
        using var past = await ShipmentApi.CompleteAsync(client, document, input.Quantity, input.ShippedOn.AddDays(-1));
        await past.AssertProblemAsync(HttpStatusCode.BadRequest, "shipment_posting_date");
        using var future = await ShipmentApi.CompleteAsync(client, document, input.Quantity, input.ShippedOn.AddDays(1));
        await future.AssertProblemAsync(HttpStatusCode.BadRequest, "shipment_posting_date");
        Assert.Equal(10m, await api.QueryAsync<decimal>(
            "SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id=$1 AND item_id=$2", input.LocationId, item));
        Assert.Equal(0m, await api.QueryAsync<decimal>(
            "SELECT shipped_quantity FROM sales.sales_order_line WHERE order_line_id=$1", input.OrderLineId));
        Assert.Equal(0L, await api.QueryAsync<long>(
            "SELECT count(*) FROM sales.shipment WHERE order_line_id=$1", input.OrderLineId));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-8")]
    public async Task Concurrent_distinct_shipments_cannot_exceed_the_ordered_quantity()
    {
        var (order, input, item) = await ShipmentScenarioAsync(quantity: 10m, openingStock: 30m);
        using var confirmation = await ConfirmAsync(order.OrderId);
        Assert.Equal(HttpStatusCode.OK, confirmation.StatusCode);
        var documents = new List<ShipmentDocumentView>();
        for (var i = 0; i < 20; i++)
            documents.Add(await ShipmentApi.PrepareAsync(client, order.OrderId, input.OrderLineId, input.LocationId, 1m));

        var requests = await Task.WhenAll(documents
            .Select(document => ShipmentApi.CompleteAsync(client, document, 1m, input.ShippedOn, Guid.NewGuid())));
        Assert.Equal(10, requests.Count(r => r.StatusCode == HttpStatusCode.OK));
        foreach (var response in requests)
        {
            if (response.StatusCode != HttpStatusCode.OK)
                await response.AssertProblemAsync(HttpStatusCode.Conflict, "shipment_over_order");
            response.Dispose();
        }
        Assert.Equal(20m, await api.QueryAsync<decimal>(
            "SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id=$1 AND item_id=$2", input.LocationId, item));
        Assert.Equal(10m, await api.QueryAsync<decimal>(
            "SELECT shipped_quantity FROM sales.sales_order_line WHERE order_line_id=$1", input.OrderLineId));
        Assert.Equal(10L, await api.QueryAsync<long>(
            "SELECT count(*) FROM sales.shipment WHERE order_line_id=$1", input.OrderLineId));
        Assert.Equal(10L, await api.QueryAsync<long>(
            "SELECT count(*) FROM inventory.stock_movement WHERE location_id=$1 AND movement_type='SALE_ISSUE'", input.LocationId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Prepared_shipment_posts_stock_once_when_responsible_employee_completes()
    {
        var (order, input, item) = await ShipmentScenarioAsync(quantity: 5m, openingStock: 10m);
        using var confirmation = await ConfirmAsync(order.OrderId);
        Assert.Equal(HttpStatusCode.OK, confirmation.StatusCode);
        using var creator = api.LoginAs(ErpRoles.Admin);
        var docs = $"/api/sales-orders/{order.OrderId}/shipment-documents";
        using var prep = await creator.PostWithKeyAsync(docs, new PrepareShipmentInput(input.OrderLineId, input.LocationId, 2, 5m));
        Assert.True(prep.StatusCode == HttpStatusCode.Created, await prep.Content.ReadAsStringAsync(Ct));
        var document = await prep.ReadAsync<ShipmentDocumentView>();
        Assert.Equal(1, document.CreatedBy);
        Assert.Equal(2, document.ResponsibleEmployeeId);
        Assert.NotEmpty(document.ShipmentNumber);
        Assert.Null(document.ShipmentId);
        Assert.Equal(10m, await OnHandAsync());
        Assert.Equal(document.DocumentId, await api.QueryAsync<int>("SELECT document_id FROM sales.shipment_document WHERE order_id=$1", order.OrderId));
        const string countSql = "SELECT count(*) FROM sales.shipment WHERE order_line_id=$1";
        Assert.Equal(0L, await api.QueryAsync<long>(countSql, input.OrderLineId));

        var completion = $"{docs}/{document.DocumentId}/completion";
        var actual = new CompleteShipmentInput(3m, input.ShippedOn);
        using var wrongActor = await creator.PostWithKeyAsync(completion, actual);
        await wrongActor.AssertProblemAsync(HttpStatusCode.Forbidden, "sales_shipment_responsible_only");
        Assert.Equal(0L, await api.QueryAsync<long>(countSql, input.OrderLineId));
        Assert.Equal(10m, await OnHandAsync());
        var key = Guid.NewGuid();
        using var completed = await client.PostWithKeyAsync(completion, actual, key);
        Assert.True(completed.StatusCode == HttpStatusCode.OK, await completed.Content.ReadAsStringAsync(Ct));
        var finish = await completed.ReadAsync<ShipmentDocumentView>();
        Assert.Equal(document.ShipmentNumber, finish.ShipmentNumber);
        Assert.Equal(1, finish.CreatedBy);
        Assert.Equal(2, finish.CompletedBy);
        Assert.Equal(3m, finish.ActualQuantity);
        Assert.NotNull(finish.ShipmentId);
        using var replay = await client.PostWithKeyAsync(completion, actual, key);
        Assert.Equal(finish.ShipmentId, (await replay.ReadAsync<ShipmentDocumentView>()).ShipmentId);
        Assert.True(replay.Headers.Contains(IdempotencyKey.ReplayedHeaderName));
        using var duplicate = await client.PostWithKeyAsync(completion, actual);
        await duplicate.AssertProblemAsync(HttpStatusCode.Conflict, "sales_shipment_already_completed");
        Assert.Equal(1L, await api.QueryAsync<long>(countSql, input.OrderLineId));
        Assert.Equal(3m, await api.QueryAsync<decimal>("SELECT m.quantity FROM inventory.stock_movement m JOIN sales.shipment s USING (movement_id) WHERE s.shipment_id=$1", finish.ShipmentId!.Value));
        Assert.Equal(7m, await OnHandAsync());
        using var documentReadBack = await client.GetAsync($"{docs}/{document.DocumentId}", Ct);
        var readBack = await documentReadBack.ReadAsync<ShipmentDocumentView>();
        Assert.Equal(finish.DocumentId, readBack.DocumentId);
        Assert.Equal(finish.ShipmentNumber, readBack.ShipmentNumber);
        Assert.Equal(finish.ShipmentId.Value, await api.QueryAsync<int>(
            "SELECT shipment_id FROM sales.shipment_document WHERE document_id=$1", document.DocumentId));
        await api.AssertConsistentAsync();

        Task<decimal> OnHandAsync() => api.QueryAsync<decimal>(
            "SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id=$1 AND item_id=$2", input.LocationId, item);
    }

    [Fact]
    public async Task Shipment_document_list_is_order_scoped_sorted_and_read_only()
    {
        var (order, input, item) = await ShipmentScenarioAsync(quantity: 5m, openingStock: 10m);
        var (other, otherInput, _) = await ShipmentScenarioAsync(quantity: 5m, openingStock: 10m);
        using var confirmed = await ConfirmAsync(order.OrderId);
        using var otherConfirmed = await ConfirmAsync(other.OrderId);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, otherConfirmed.StatusCode);

        var route = ShipmentApi.Documents(order.OrderId);
        using var empty = await client.GetAsync(route, Ct);
        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
        Assert.Empty(await empty.ReadAsync<ShipmentDocumentView[]>());

        var first = await ShipmentApi.PrepareAsync(client, order.OrderId, input.OrderLineId, input.LocationId, 1m);
        var excluded = await ShipmentApi.PrepareAsync(client, other.OrderId, otherInput.OrderLineId, otherInput.LocationId, 1m);
        var second = await ShipmentApi.PrepareAsync(client, order.OrderId, input.OrderLineId, input.LocationId, 1m);
        using var completion = await ShipmentApi.CompleteAsync(client, second, 1m, input.ShippedOn);
        Assert.Equal(HttpStatusCode.OK, completion.StatusCode);
        var completed = await completion.ReadAsync<ShipmentDocumentView>();

        using var anonymous = api.Anonymous();
        using var denied = await anonymous.GetAsync(route, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        using var unknown = await client.GetAsync(ShipmentApi.Documents(int.MaxValue), Ct);
        await unknown.AssertProblemAsync(HttpStatusCode.NotFound, "sales_order_not_found");
        using var wrongDetail = await client.GetAsync($"{route}/{excluded.DocumentId}", Ct);
        await wrongDetail.AssertProblemAsync(HttpStatusCode.NotFound, "sales_shipment_document_not_found");

        for (var i = 0; i < 2; i++)
        {
            using var response = await client.GetAsync(route, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var documents = await response.ReadAsync<ShipmentDocumentView[]>();
            Assert.Equal(new[] { first.DocumentId, second.DocumentId }, documents.Select(doc => doc.DocumentId));
            Assert.All(documents, doc => Assert.Equal(order.OrderId, doc.OrderId));
            Assert.Equal(first.ShipmentNumber, documents[0].ShipmentNumber);
            Assert.Null(documents[0].ShipmentId);
            Assert.Equal(completed.ShipmentNumber, documents[1].ShipmentNumber);
            Assert.Equal(completed.ShipmentId, documents[1].ShipmentId);
        }
        Assert.Equal(2L, await api.QueryAsync<long>("SELECT count(*) FROM sales.shipment_document WHERE order_id=$1", order.OrderId));
        Assert.Equal(1L, await api.QueryAsync<long>("SELECT count(*) FROM sales.shipment WHERE order_line_id=$1", input.OrderLineId));
        Assert.Equal(9m, await api.QueryAsync<decimal>(
            "SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id=$1 AND item_id=$2", input.LocationId, item));
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "SAL-17")]
    public async Task Shipment_documents_only_flag_the_reversed_movement_and_preserve_completed_history()
    {
        var (order, input, item) = await ShipmentScenarioAsync(quantity: 5m, openingStock: 10m);
        using var confirmed = await ConfirmAsync(order.OrderId);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);

        var pending = await ShipmentApi.PrepareAsync(client, order.OrderId, input.OrderLineId, input.LocationId, 1m);
        var shipmentA = await ShipmentApi.PrepareAsync(client, order.OrderId, input.OrderLineId, input.LocationId, 1m);
        var shipmentB = await ShipmentApi.PrepareAsync(client, order.OrderId, input.OrderLineId, input.LocationId, 2m);
        Assert.False(pending.IsReversed);
        using var completeA = await ShipmentApi.CompleteAsync(client, shipmentA, 1m, input.ShippedOn);
        using var completeB = await ShipmentApi.CompleteAsync(client, shipmentB, 2m, input.ShippedOn);
        Assert.Equal(HttpStatusCode.OK, completeA.StatusCode);
        Assert.Equal(HttpStatusCode.OK, completeB.StatusCode);
        var completedA = await completeA.ReadAsync<ShipmentDocumentView>();
        var completedB = await completeB.ReadAsync<ShipmentDocumentView>();
        Assert.False(completedA.IsReversed);
        Assert.False(completedB.IsReversed);
        Assert.NotNull(completedA.ShipmentId);
        Assert.NotNull(completedB.ShipmentId);
        Assert.Equal(7m, await OnHandAsync());

        var docsRoute = ShipmentApi.Documents(order.OrderId);
        using (var before = await client.GetAsync(docsRoute, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, before.StatusCode);
            Assert.All(await before.ReadAsync<ShipmentDocumentView[]>(), doc => Assert.False(doc.IsReversed));
        }
        var route = $"{Orders}/{order.OrderId}/shipments/{completedA.ShipmentId}/reversal";
        var key = Guid.NewGuid();
        var inputReverse = new { Reason = "Incorrect outbound document" };
        using var reverse = await client.PostWithKeyAsync(route, inputReverse, key);
        Assert.Equal(HttpStatusCode.OK, reverse.StatusCode);
        using var replay = await client.PostWithKeyAsync(route, inputReverse, key);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(await reverse.Content.ReadAsStringAsync(Ct), await replay.Content.ReadAsStringAsync(Ct));

        using var after = await client.GetAsync(docsRoute, Ct);
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        using var wire = System.Text.Json.JsonDocument.Parse(await after.Content.ReadAsStringAsync(Ct));
        var rows = wire.RootElement.EnumerateArray().ToArray();
        Assert.Equal(new[] { pending.DocumentId, shipmentA.DocumentId, shipmentB.DocumentId },
            rows.Select(row => row.GetProperty("documentId").GetInt32()));
        Assert.Equal(new[] { false, true, false }, rows.Select(row => row.GetProperty("isReversed").GetBoolean()));

        using var detail = await client.GetAsync($"{docsRoute}/{shipmentA.DocumentId}", Ct);
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        var reversed = await detail.ReadAsync<ShipmentDocumentView>();
        Assert.True(reversed.IsReversed);
        Assert.Equal(completedA.ShipmentId, reversed.ShipmentId);
        Assert.Equal(completedA.ShipmentNumber, reversed.ShipmentNumber);
        Assert.Equal(completedA.ActualQuantity, reversed.ActualQuantity);
        Assert.Equal(completedA.CompletedOn, reversed.CompletedOn);
        Assert.Equal(completedA.CompletedBy, reversed.CompletedBy);
        Assert.Equal(8m, await OnHandAsync());
        Assert.Equal(1L, await api.QueryAsync<long>("""
            SELECT count(*) FROM inventory.stock_movement r
            JOIN sales.shipment s ON s.movement_id=r.reverses_movement_id WHERE s.shipment_id=$1
            """, completedA.ShipmentId!.Value));
        await api.AssertConsistentAsync();

        Task<decimal> OnHandAsync() => api.QueryAsync<decimal>(
            "SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id=$1 AND item_id=$2", input.LocationId, item);
    }

    [Fact]
    public async Task Pending_shipment_reassignment_keeps_number_and_audits_actor()
    {
        var (order, input, item) = await ShipmentScenarioAsync(quantity: 5m, openingStock: 10m);
        using var confirmed = await ConfirmAsync(order.OrderId);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        var newId = await api.CreateEmployeeAsync();
        var (_, assignee) = await api.CreateUserAsync(newId, ErpRoles.Sales);
        using var newPerformer = assignee;
        using var creator = api.LoginAs(ErpRoles.Admin);
        var route = $"/api/sales-orders/{order.OrderId}/shipment-documents";
        using var prepared = await creator.PostWithKeyAsync(route, new PrepareShipmentInput(input.OrderLineId, input.LocationId, 2, 5m));
        var before = await prepared.ReadAsync<ShipmentDocumentView>();
        var doc = $"{route}/{before.DocumentId}";
        using var reassigned = await creator.PostWithKeyAsync($"{doc}/responsibility", new ReassignShipmentInput(newId));
        Assert.True(reassigned.StatusCode == HttpStatusCode.OK, await reassigned.Content.ReadAsStringAsync(Ct));
        var after = await reassigned.ReadAsync<ShipmentDocumentView>();
        Assert.Equal(before.ShipmentNumber, after.ShipmentNumber);
        Assert.Equal(1, after.CreatedBy);
        Assert.Equal(newId, after.ResponsibleEmployeeId);
        Assert.Null(after.ShipmentId);
        Assert.Equal(10m, await api.QueryAsync<decimal>(
            "SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id=$1 AND item_id=$2", input.LocationId, item));
        Assert.Equal(1L, await api.QueryAsync<long>("""
            SELECT count(*) FROM sales.shipment_document_reassignment WHERE document_id=$1
            AND previous_employee_id=2 AND new_employee_id=$2 AND changed_by=1 AND changed_at IS NOT NULL
            """, before.DocumentId, newId));
        var completion = new CompleteShipmentInput(3m, input.ShippedOn);
        using var stale = await client.PostWithKeyAsync($"{doc}/completion", completion);
        await stale.AssertProblemAsync(HttpStatusCode.Forbidden, "sales_shipment_responsible_only");
        using var posted = await newPerformer.PostWithKeyAsync($"{doc}/completion", completion);
        Assert.Equal(newId, (await posted.ReadAsync<ShipmentDocumentView>()).CompletedBy);
        using var tooLate = await creator.PostWithKeyAsync($"{doc}/responsibility", new ReassignShipmentInput(2));
        await tooLate.AssertProblemAsync(HttpStatusCode.Conflict, "sales_shipment_already_completed");
    }

    [Fact]
    public async Task Shipment_assignee_needs_active_sales_or_admin_account_before_preparation_or_reassignment()
    {
        var (order, input, _) = await ShipmentScenarioAsync(quantity: 5m, openingStock: 10m);
        using var confirmed = await ConfirmAsync(order.OrderId);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        var withoutAccount = await api.CreateEmployeeAsync();
        var route = $"/api/sales-orders/{order.OrderId}/shipment-documents";

        foreach (var ineligible in new[] { 3, withoutAccount })
        {
            using var rejected = await client.PostWithKeyAsync(route, new PrepareShipmentInput(input.OrderLineId, input.LocationId, ineligible, 5m));
            await rejected.AssertProblemAsync(HttpStatusCode.Conflict, "sales_shipment_assignee_ineligible");
        }
        Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM sales.shipment_document WHERE order_id=$1", order.OrderId));

        using var prepared = await client.PostWithKeyAsync(route, new PrepareShipmentInput(input.OrderLineId, input.LocationId, 2, 5m));
        var document = await prepared.ReadAsync<ShipmentDocumentView>();
        using var reassignment = await client.PostWithKeyAsync($"{route}/{document.DocumentId}/responsibility", new ReassignShipmentInput(3));
        await reassignment.AssertProblemAsync(HttpStatusCode.Conflict, "sales_shipment_assignee_ineligible");
        Assert.Equal(2, await api.QueryAsync<int>("SELECT responsible_employee_id FROM sales.shipment_document WHERE document_id=$1", document.DocumentId));
        Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM sales.shipment_document_reassignment WHERE document_id=$1", document.DocumentId));
    }

    [Fact]
    public async Task Temporary_sign_in_lock_does_not_change_assignee_eligibility_but_admin_lock_does()
    {
        var (order, input, _) = await ShipmentScenarioAsync(quantity: 5m, openingStock: 10m);
        using var confirmed = await ConfirmAsync(order.OrderId);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        var (assignee, session) = await api.CreateUserAsync(ErpRoles.Sales);
        using var existingSession = session;
        using var initialRead = await existingSession.GetAsync($"{Orders}/{order.OrderId}", Ct);
        Assert.Equal(HttpStatusCode.OK, initialRead.StatusCode);
        using var admin = api.LoginAs(ErpRoles.Admin);
        var route = $"{Orders}/{order.OrderId}/shipment-documents";

        // Seed the account state directly in the disposable test database, not via sign-in requests.
        await api.ExecuteAsync("UPDATE auth.user SET lockout_end=$1 WHERE id=$2",
            DateTimeOffset.UtcNow.AddMinutes(30), assignee.UserId);
        var prepare = new PrepareShipmentInput(input.OrderLineId, input.LocationId, assignee.EmployeeId, 1m);
        using var prepared = await admin.PostWithKeyAsync(route, prepare);
        Assert.Equal(HttpStatusCode.Created, prepared.StatusCode);
        var doc = await prepared.ReadAsync<ShipmentDocumentView>();
        using var completed = await existingSession.PostWithKeyAsync($"{route}/{doc.DocumentId}/completion",
            new CompleteShipmentInput(1m, input.ShippedOn));
        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        Assert.Equal(assignee.EmployeeId, (await completed.ReadAsync<ShipmentDocumentView>()).CompletedBy);

        using var locked = await admin.PostAsync($"/api/users/{assignee.UserId}/lock", null, Ct);
        Assert.Equal(HttpStatusCode.OK, locked.StatusCode);
        using var rejected = await admin.PostWithKeyAsync(route, prepare);
        await rejected.AssertProblemAsync(HttpStatusCode.Conflict, "sales_shipment_assignee_ineligible");
        Assert.Equal(1L, await api.QueryAsync<long>(
            "SELECT count(*) FROM sales.shipment_document WHERE order_id=$1", order.OrderId));
        await api.AssertConsistentAsync();
    }

    [Theory]
    [InlineData(5, 10, "shipment_over_order")]
    [InlineData(20, 5, "insufficient_stock")]
    public async Task Distinct_documents_competing_for_one_order_line_respect_both_quantity_and_stock_limits(
        int ordered, int openingStock, string rejection)
    {
        var (order, input, item) = await ShipmentScenarioAsync(quantity: ordered, openingStock: openingStock);
        using var confirmed = await ConfirmAsync(order.OrderId);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        var route = $"{Orders}/{order.OrderId}/shipment-documents";
        var docs = new List<ShipmentDocumentView>();
        for (var i = 0; i < 20; i++)
        {
            using var prepared = await client.PostWithKeyAsync(route,
                new PrepareShipmentInput(input.OrderLineId, input.LocationId, 2, 1m));
            Assert.Equal(HttpStatusCode.Created, prepared.StatusCode);
            docs.Add(await prepared.ReadAsync<ShipmentDocumentView>());
        }
        Assert.Equal(20, docs.Select(doc => doc.DocumentId).Distinct().Count());
        var requests = await Http.ParallelAsync(20, number =>
            client.PostWithKeyAsync($"{route}/{docs[number - 1].DocumentId}/completion",
                new CompleteShipmentInput(1m, input.ShippedOn), Guid.NewGuid()));
        var accepted = new List<int>();
        try
        {
            for (var i = 0; i < requests.Length; i++)
            {
                if (requests[i].StatusCode == HttpStatusCode.OK)
                {
                    var complete = await requests[i].ReadAsync<ShipmentDocumentView>();
                    Assert.Equal(docs[i].DocumentId, complete.DocumentId);
                    Assert.Equal(docs[i].ShipmentNumber, complete.ShipmentNumber);
                    Assert.Equal(1m, complete.ActualQuantity);
                    Assert.NotNull(complete.ShipmentId);
                    accepted.Add(complete.ShipmentId.Value);
                }
                else
                    await requests[i].AssertProblemAsync(HttpStatusCode.Conflict, rejection);
            }
        }
        finally
        {
            foreach (var response in requests)
                response.Dispose();
        }
        Assert.Equal(5, accepted.Count);
        Assert.Equal(5, accepted.Distinct().Count());
        foreach (var shipmentId in accepted)
            Assert.Equal(1m, await api.QueryAsync<decimal>("""
                SELECT m.quantity FROM sales.shipment s
                JOIN inventory.stock_movement m USING (movement_id)
                JOIN sales.shipment_document d USING (shipment_id)
                WHERE s.shipment_id=$1 AND d.actual_quantity=1 AND m.movement_type='SALE_ISSUE'
                """, shipmentId));
        Assert.Equal(15L, await api.QueryAsync<long>("""
            SELECT count(*) FROM sales.shipment_document
            WHERE order_id=$1 AND shipment_id IS NULL AND actual_quantity IS NULL
            AND completed_by IS NULL AND completed_on IS NULL
            """, order.OrderId));
        Assert.Equal(5m, await api.QueryAsync<decimal>(
            "SELECT shipped_quantity FROM sales.sales_order_line WHERE order_line_id=$1", input.OrderLineId));
        Assert.Equal(openingStock - 5m, await api.QueryAsync<decimal>(
            "SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id=$1 AND item_id=$2", input.LocationId, item));
        Assert.Equal(5L, await api.QueryAsync<long>(
            "SELECT count(*) FROM inventory.stock_movement WHERE location_id=$1 AND item_id=$2 AND movement_type='SALE_ISSUE'",
            input.LocationId, item));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Competing_completions_with_distinct_keys_post_one_shipment_and_one_stock_issue()
    {
        var (order, input, item) = await ShipmentScenarioAsync(quantity: 5m, openingStock: 10m);
        using var confirmed = await ConfirmAsync(order.OrderId);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        var route = $"{Orders}/{order.OrderId}/shipment-documents";
        using var prepared = await client.PostWithKeyAsync(route,
            new PrepareShipmentInput(input.OrderLineId, input.LocationId, 2, 5m));
        Assert.Equal(HttpStatusCode.Created, prepared.StatusCode);
        var before = await prepared.ReadAsync<ShipmentDocumentView>();
        var completion = $"{route}/{before.DocumentId}/completion";
        var actual = new CompleteShipmentInput(3m, input.ShippedOn);

        var requests = await Http.ParallelAsync(6, _ => client.PostWithKeyAsync(completion, actual, Guid.NewGuid()));
        ShipmentDocumentView? result = null;
        foreach (var response in requests)
        {
            using (response)
            {
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    Assert.Null(result);
                    result = await response.ReadAsync<ShipmentDocumentView>();
                }
                else
                    await response.AssertProblemAsync(HttpStatusCode.Conflict, "sales_shipment_already_completed");
            }
        }
        Assert.NotNull(result);
        Assert.Equal(before.DocumentId, result.DocumentId);
        Assert.Equal(before.ShipmentNumber, result.ShipmentNumber);
        Assert.Equal(3m, result.ActualQuantity);
        Assert.Equal(3m, await api.QueryAsync<decimal>(
            "SELECT shipped_quantity FROM sales.sales_order_line WHERE order_line_id=$1", input.OrderLineId));
        Assert.Equal(7m, await api.QueryAsync<decimal>(
            "SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id=$1 AND item_id=$2", input.LocationId, item));
        Assert.Equal(1L, await api.QueryAsync<long>(
            "SELECT count(*) FROM sales.shipment WHERE order_line_id=$1", input.OrderLineId));
        Assert.Equal(1L, await api.QueryAsync<long>(
            "SELECT count(*) FROM inventory.stock_movement WHERE location_id=$1 AND movement_type='SALE_ISSUE'", input.LocationId));
        Assert.Equal(result.ShipmentId, await api.QueryAsync<int>(
            "SELECT shipment_id FROM sales.shipment_document WHERE document_id=$1", before.DocumentId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Prepared_document_remains_pending_without_stock_side_effects_after_failed_completion()
    {
        var (order, input, item) = await ShipmentScenarioAsync(quantity: 5m, openingStock: 2m);
        using var confirmed = await ConfirmAsync(order.OrderId);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        var route = $"{Orders}/{order.OrderId}/shipment-documents";
        using var prepared = await client.PostWithKeyAsync(route,
            new PrepareShipmentInput(input.OrderLineId, input.LocationId, 2, 5m));
        Assert.Equal(HttpStatusCode.Created, prepared.StatusCode);
        var before = await prepared.ReadAsync<ShipmentDocumentView>();
        var doc = $"{route}/{before.DocumentId}";
        var key = Guid.NewGuid();

        using var failed = await client.PostWithKeyAsync($"{doc}/completion",
            new CompleteShipmentInput(3m, input.ShippedOn), key);
        await failed.AssertProblemAsync(HttpStatusCode.Conflict, "insufficient_stock");
        using var read = await client.GetAsync(doc, Ct);
        var after = await read.ReadAsync<ShipmentDocumentView>();
        Assert.Equal(before.DocumentId, after.DocumentId);
        Assert.Equal(before.ShipmentNumber, after.ShipmentNumber);
        Assert.Equal(before.ResponsibleEmployeeId, after.ResponsibleEmployeeId);
        Assert.Null(after.ShipmentId);
        Assert.Null(after.ActualQuantity);
        Assert.Null(after.CompletedBy);
        Assert.Null(after.CompletedOn);
        Assert.Equal(1L, await api.QueryAsync<long>("""
            SELECT count(*) FROM sales.shipment_document
            WHERE document_id=$1 AND shipment_id IS NULL AND actual_quantity IS NULL
            AND completed_by IS NULL AND completed_on IS NULL
            """, before.DocumentId));
        Assert.Equal(2m, await api.QueryAsync<decimal>(
            "SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id=$1 AND item_id=$2", input.LocationId, item));
        Assert.Equal(0m, await api.QueryAsync<decimal>(
            "SELECT shipped_quantity FROM sales.sales_order_line WHERE order_line_id=$1", input.OrderLineId));
        Assert.Equal(0L, await api.QueryAsync<long>(
            "SELECT count(*) FROM sales.shipment WHERE order_line_id=$1", input.OrderLineId));
        Assert.Equal(0L, await api.QueryAsync<long>(
            "SELECT count(*) FROM inventory.stock_movement WHERE location_id=$1 AND movement_type='SALE_ISSUE'", input.LocationId));
        Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM api.idempotency_key WHERE key=$1", key));
        await api.AssertConsistentAsync();
    }

    private sealed record ShipmentFixture(int OrderLineId, int LocationId, decimal Quantity, DateOnly ShippedOn);

    private async Task<(OrderHeader Order, ShipmentFixture Input, int Item)> ShipmentScenarioAsync(decimal quantity, decimal openingStock)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        using var created = await client.PostAsJsonAsync(Orders, (await NewOrderInputAsync()) with { OrderedOn = today }, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var order = await created.ReadAsync<OrderHeader>();
        var item = await api.QueryAsync<int>(
            "SELECT item_id FROM core.item WHERE is_active AND is_sellable AND NOT is_serialized AND unit_code='PIECE' ORDER BY item_id LIMIT 1");
        var line = await AddAsync(order.OrderId, new(item, quantity, 50m, 20m));
        var location = await api.QueryAsync<int>(
            "INSERT INTO inventory.stock_location(location_code, location_name, location_type) VALUES ($1,'Shipment test','STORE') RETURNING location_id",
            ("T" + Guid.NewGuid().ToString("N"))[..10]);
        await api.ExecuteAsync("""
            INSERT INTO inventory.stock_movement (movement_type, location_id, item_id, quantity, moved_on, recorded_by, reason)
            VALUES ('ADJUSTMENT_IN',$1,$2,$3,$4,2,'Shipment test opening stock')
            """, location, item, openingStock, today);
        return (order, new(line.OrderLineId, location, 2m, today), item);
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
