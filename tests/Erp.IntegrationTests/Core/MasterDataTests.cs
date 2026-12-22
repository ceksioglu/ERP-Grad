using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Erp.Core.Features.Customers;
using Erp.Core.Features.Departments;
using Erp.Core.Features.Employees;
using Erp.Core.Features.Items;
using Erp.Core.Features.MasterData;
using Erp.Core.Features.Reference;
using Erp.Core.Features.Suppliers;
using Erp.IntegrationTests.Infrastructure;
using Erp.Shared.Contracts.Core;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Npgsql;

namespace Erp.IntegrationTests.Core;

/// <summary>Master data: customers, suppliers, departments, items, reference lists and employees.</summary>
public sealed partial class MasterDataTests(ErpApi api) : IClassFixture<ErpApi>
{
    private readonly HttpClient admin = api.LoginAs(ErpRoles.Admin);
    private readonly HttpClient sales = api.LoginAs(ErpRoles.Sales);
    private readonly HttpClient purchasing = api.LoginAs(ErpRoles.Purchasing);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [GeneratedRegex(@"^M-\d{4}$")]
    private static partial Regex CustomerNumber();

    /// <summary>A new, valid VKN: nine random digits and the check digit that fits.</summary>
    private static string NewVkn()
    {
        var start = Random.Shared.Next(100_000_000, 999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Enumerable.Range(0, 10).Select(digit => start + digit).First(TaxNumbers.IsValidVkn);
    }

    /// <summary>A new, valid TC kimlik no: nine random digits and the two check digits that fit.</summary>
    private static string NewTckn()
    {
        var start = Random.Shared.Next(100_000_000, 999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Enumerable.Range(0, 100).Select(digits => start + digits.ToString("D2", System.Globalization.CultureInfo.InvariantCulture)).First(TaxNumbers.IsValidTckn);
    }

    private static CustomerRequest Customer(string type = "CORPORATE", string? taxNumber = null) =>
        new("Ahşap Mobilya A.Ş.", type, "Kadıköy", taxNumber, "Elif Yıldız", "elif@example.com", "+90 216 000 00 00", "Moda Cad. 1", "İstanbul");

    private static SupplierRequest Supplier(string? taxNumber = null) =>
        new("Orman Kereste Ltd.", "Bolu", taxNumber, "Ali Kurt", "ali@example.com", null, null, "Bolu", 30);

    private static ItemRequest Item(string code, string unit = "PIECE", bool sellable = false, decimal? price = null) =>
        new(code, "Oak leg", null, "COMPONENT", unit, true, false, false, sellable, false, 12.5m, price, 10, 7);

    [Fact]
    public async Task Sales_adds_a_numbered_customer_and_retires_it()
    {
        var created = await sales.PostAsJsonAsync("/api/customers", Customer(taxNumber: NewVkn()), Cancel);
        var customer = await created.ReadAsync<CustomerDetails>();
        var retired = await (await sales.PostAsync($"/api/customers/{customer.CustomerId}/deactivate", null, Cancel)).ReadAsync<CustomerDetails>();
        var active = await sales.GetFromJsonAsync<Paged<CustomerDetails>>($"/api/customers?search={customer.CustomerCode}", Cancel);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Matches(CustomerNumber(), customer.CustomerCode);
        Assert.True(string.CompareOrdinal(customer.CustomerCode, "M-0006") > 0); // after the sample customers
        Assert.Equal(("CORPORATE", "Corporate"), (customer.CustomerType, customer.CustomerTypeLabel));
        Assert.False(retired.IsActive);
        Assert.Empty(active!.Items);
    }

    [Fact]
    public async Task Twenty_customers_added_at_once_get_twenty_numbers()
    {
        var responses = await Http.ParallelAsync(20, _ => sales.PostAsJsonAsync("/api/customers", Customer(), Cancel));

        var codes = new List<string>();
        foreach (var response in responses)
        {
            codes.Add((await response.ReadAsync<CustomerDetails>()).CustomerCode);
        }
        Assert.Equal(20, codes.Distinct().Count());
    }

    [Theory]
    [InlineData("CORPORATE", "1234567891")]  // a VKN with the wrong check digit
    [InlineData("CORPORATE", "12345678950")] // a valid TC kimlik no, but a company has a VKN
    [InlineData("INDIVIDUAL", "1234567890")] // a valid VKN, but a person has a TC kimlik no
    [InlineData("INDIVIDUAL", "12345678901")]
    public async Task An_invalid_tax_number_is_refused(string type, string taxNumber)
    {
        var response = await sales.PostAsJsonAsync("/api/customers", Customer(type, taxNumber), Cancel);

        await response.AssertProblemAsync(HttpStatusCode.BadRequest, "invalid_tax_number");
    }

    [Fact]
    public async Task A_person_has_a_TC_kimlik_no_and_numbers_are_unique()
    {
        var number = NewTckn();

        var first = await sales.PostAsJsonAsync("/api/customers", Customer("INDIVIDUAL", number), Cancel);
        var second = await sales.PostAsJsonAsync("/api/customers", Customer("INDIVIDUAL", number), Cancel);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        await second.AssertProblemAsync(HttpStatusCode.Conflict, "customer_tax_number_taken");
    }

    [Fact]
    public async Task An_old_number_that_stays_the_same_isnt_checked_again_but_a_changed_one_is()
    {
        var customer = await (await sales.PostAsJsonAsync("/api/customers", Customer(), Cancel)).ReadAsync<CustomerDetails>();
        await api.ExecuteAsync("UPDATE core.customer SET tax_number = '1111111111' WHERE customer_id = $1", customer.CustomerId); // from before the check

        var unchanged = await sales.PutAsJsonAsync($"/api/customers/{customer.CustomerId}", Customer(taxNumber: "1111111111") with { City = "Ankara" }, Cancel);
        var changed = await sales.PutAsJsonAsync($"/api/customers/{customer.CustomerId}", Customer(taxNumber: "1111111112"), Cancel);

        Assert.Equal("Ankara", (await unchanged.ReadAsync<CustomerDetails>()).City);
        await changed.AssertProblemAsync(HttpStatusCode.BadRequest, "invalid_tax_number");
    }

    [Fact]
    public async Task The_sample_tax_numbers_are_valid()
    {
        var customers = await admin.GetFromJsonAsync<Paged<CustomerDetails>>("/api/customers?search=M-000&pageSize=200&includeInactive=true", Cancel);
        var suppliers = await admin.GetFromJsonAsync<Paged<SupplierDetails>>("/api/suppliers?search=T-000&pageSize=200&includeInactive=true", Cancel);

        // Only the samples: other tests here add customers, one of them with an old invalid number on purpose.
        Assert.Equal(6, customers!.Items.Count(customer => string.CompareOrdinal(customer.CustomerCode, "M-0006") <= 0));
        Assert.All(customers.Items.Where(customer => string.CompareOrdinal(customer.CustomerCode, "M-0006") <= 0 && customer.TaxNumber is not null), customer =>
            Assert.True(customer.CustomerType == "INDIVIDUAL" ? TaxNumbers.IsValidTckn(customer.TaxNumber!) : TaxNumbers.IsValidVkn(customer.TaxNumber!), customer.CustomerCode));
        Assert.All(suppliers!.Items.Where(supplier => string.CompareOrdinal(supplier.SupplierCode, "T-0006") <= 0 && supplier.TaxNumber is not null), supplier =>
            Assert.True(TaxNumbers.IsValidVkn(supplier.TaxNumber!), supplier.SupplierCode));
    }

    [Fact]
    public async Task Blank_optional_fields_are_saved_as_empty_and_a_tax_number_is_trimmed()
    {
        var number = NewTckn();

        var response = await sales.PostAsJsonAsync("/api/customers",
            Customer("INDIVIDUAL", $" {number}  ") with { Email = "", Phone = " ", TaxOffice = "" }, Cancel);

        var customer = await response.ReadAsync<CustomerDetails>();
        Assert.Equal((number, null, null, null), (customer.TaxNumber, customer.Email, customer.Phone, customer.TaxOffice));
        await (await sales.PostAsJsonAsync("/api/customers", Customer() with { Email = "not-an-email" }, Cancel))
            .AssertProblemAsync(HttpStatusCode.BadRequest, "invalid_request");
    }

    [Fact]
    public async Task Search_takes_percent_and_underscore_literally()
    {
        var tag = $"Q{Random.Shared.Next(100_000):D5}";
        await admin.PostAsJsonAsync("/api/items", Item($"T-{tag}A") with { ItemName = $"{tag} 50% oak" }, Cancel);
        await admin.PostAsJsonAsync("/api/items", Item($"T-{tag}B") with { ItemName = $"{tag} 5000 oak" }, Cancel);

        var percent = await admin.GetFromJsonAsync<Paged<ItemDetails>>($"/api/items?search={Uri.EscapeDataString(tag + " 50%")}", Cancel);
        var underscore = await admin.GetFromJsonAsync<Paged<ItemDetails>>($"/api/items?search={Uri.EscapeDataString(tag + "_")}", Cancel);

        Assert.Equal([$"T-{tag}A"], percent!.Items.Select(item => item.ItemCode));
        Assert.Empty(underscore!.Items);
    }

    [Fact]
    public async Task Manufacturable_lists_only_the_items_the_company_makes()
    {
        var tag = $"Q{Random.Shared.Next(100_000):D5}";
        await admin.PostAsJsonAsync("/api/items", Item($"T-{tag}B") with { ItemName = $"{tag} bought" }, Cancel);
        await admin.PostAsJsonAsync("/api/items", Item($"T-{tag}M") with { ItemName = $"{tag} made", IsPurchasable = false, IsManufacturable = true }, Cancel);

        var all = await admin.GetFromJsonAsync<Paged<ItemDetails>>($"/api/items?search={tag}", Cancel);
        var made = await admin.GetFromJsonAsync<Paged<ItemDetails>>($"/api/items?search={tag}&manufacturable=true", Cancel);

        Assert.Equal([$"T-{tag}B", $"T-{tag}M"], all!.Items.Select(item => item.ItemCode));
        Assert.Equal([$"T-{tag}M"], made!.Items.Select(item => item.ItemCode));
        Assert.Equal(1, made.Total);
    }

    [Theory]
    [InlineData(ErpRoles.Purchasing, "/api/customers")]
    [InlineData(ErpRoles.Production, "/api/customers")]
    [InlineData(ErpRoles.Sales, "/api/suppliers")]
    [InlineData(ErpRoles.Production, "/api/suppliers")]
    [InlineData(ErpRoles.Sales, "/api/items")]
    [InlineData(ErpRoles.HR, "/api/departments")]
    public async Task Each_kind_of_master_data_has_its_writers(string role, string path)
    {
        var response = await api.LoginAs(role).PostAsJsonAsync(path, new { }, Cancel);

        await response.AssertProblemAsync(HttpStatusCode.Forbidden, "forbidden");
    }

    [Fact]
    public async Task Purchasing_adds_a_numbered_supplier()
    {
        var supplier = await (await purchasing.PostAsJsonAsync("/api/suppliers", Supplier(NewVkn()), Cancel)).ReadAsync<SupplierDetails>();
        var invalid = await purchasing.PostAsJsonAsync("/api/suppliers", Supplier("12345678950"), Cancel);

        Assert.Matches(@"^T-\d{4}$", supplier.SupplierCode);
        Assert.Equal(30, supplier.PaymentTermsDays);
        await invalid.AssertProblemAsync(HttpStatusCode.BadRequest, "invalid_tax_number");
    }

    [Fact]
    public async Task A_department_cant_sit_under_itself()
    {
        var top = await (await admin.PostAsJsonAsync("/api/departments", new DepartmentRequest(NewCode(), NewCode(), null, null, null), Cancel)).ReadAsync<DepartmentDetails>();
        var middle = await (await admin.PostAsJsonAsync("/api/departments", new DepartmentRequest(NewCode(), NewCode(), null, null, top.DepartmentId), Cancel)).ReadAsync<DepartmentDetails>();
        var bottom = await (await admin.PostAsJsonAsync("/api/departments", new DepartmentRequest(NewCode(), NewCode(), null, null, middle.DepartmentId), Cancel)).ReadAsync<DepartmentDetails>();

        var loop = await admin.PutAsJsonAsync($"/api/departments/{top.DepartmentId}", new DepartmentRequest(top.DepartmentCode, top.DepartmentName, null, null, bottom.DepartmentId), Cancel);
        var own = await admin.PutAsJsonAsync($"/api/departments/{top.DepartmentId}", new DepartmentRequest(top.DepartmentCode, top.DepartmentName, null, null, top.DepartmentId), Cancel);
        var missing = await admin.PostAsJsonAsync("/api/departments", new DepartmentRequest(NewCode(), NewCode(), null, null, 99_999), Cancel);
        var moved = await admin.PutAsJsonAsync($"/api/departments/{bottom.DepartmentId}", new DepartmentRequest(bottom.DepartmentCode, bottom.DepartmentName, null, null, top.DepartmentId), Cancel);

        Assert.Equal(top.DepartmentCode, middle.ParentDepartmentCode);
        await loop.AssertProblemAsync(HttpStatusCode.BadRequest, "department_loop");
        await own.AssertProblemAsync(HttpStatusCode.BadRequest, "department_own_parent");
        await missing.AssertProblemAsync(HttpStatusCode.BadRequest, "parent_department_not_found");
        Assert.Equal(top.DepartmentId, (await moved.ReadAsync<DepartmentDetails>()).ParentDepartmentId);
    }

    // HR-8: a department with staff can't be closed. HR's own commands aren't here, so its rows are written directly.

    [Theory]
    [Trait("Rule", "HR-8")]
    [InlineData("ACTIVE")]
    [InlineData("ON_LEAVE")]
    [InlineData("SUSPENDED")]
    public async Task A_department_closes_only_once_its_last_assignment_has_ended(string status)
    {
        var department = await NewDepartmentAsync();
        var assignment = await AssignAsync(department.DepartmentId, await HireAsync(status));

        var staffed = await CloseAsync(department);
        await EndAssignmentAsync(assignment, Today); // still employed, and today is their last day here
        var lastDay = await CloseAsync(department);
        var whileStaffed = await (await admin.GetAsync($"/api/departments/{department.DepartmentId}", Cancel)).ReadAsync<DepartmentDetails>();
        await EndAssignmentAsync(assignment, Today.AddDays(-1));
        var empty = await CloseAsync(department);

        var problem = await staffed.AssertProblemAsync(HttpStatusCode.Conflict, "department_has_staff");
        Assert.Contains(department.DepartmentCode, problem.GetProperty("title").GetString());
        await lastDay.AssertProblemAsync(HttpStatusCode.Conflict, "department_has_staff");
        Assert.True(whileStaffed.IsActive);
        Assert.False((await empty.ReadAsync<DepartmentDetails>()).IsActive);
        Assert.Equal(department.DepartmentId, await api.QueryAsync<int>("SELECT department_id FROM hr.assignment WHERE assignment_id = $1", assignment)); // history stays
        await api.AssertConsistentAsync();
    }

    [Theory]
    [Trait("Rule", "HR-8")]
    [InlineData("TERMINATED", "RESIGNED")]
    [InlineData("RETIRED", "RETIRED")]
    public async Task A_department_closes_on_the_day_its_last_employee_leaves_the_company(string status, string reason)
    {
        var department = await NewDepartmentAsync();
        var employment = await HireAsync("ACTIVE");
        var colleague = await HireAsync("ACTIVE");
        await EndAssignmentAsync(await AssignAsync(department.DepartmentId, employment), Today);
        var transferred = await AssignAsync(department.DepartmentId, colleague);
        await EndAssignmentAsync(transferred, Today);
        await api.ExecuteAsync( // as HR-4 records it: the employee is deactivated too
            """
            WITH employment AS (
                UPDATE hr.employment SET status = $2, left_on = $3, leaving_reason = $4 WHERE employment_id = $1 RETURNING employee_id)
            UPDATE core.employee SET is_active = false WHERE employee_id = (SELECT employee_id FROM employment)
            """,
            employment, status, Today, reason);

        var withColleague = await CloseAsync(department);
        await EndAssignmentAsync(transferred, Today.AddDays(-1));
        var empty = await CloseAsync(department);

        var problem = await withColleague.AssertProblemAsync(HttpStatusCode.Conflict, "department_has_staff");
        Assert.Contains("(1)", problem.GetProperty("title").GetString()); // the one who left doesn't count, the one who moves tomorrow does
        Assert.False((await empty.ReadAsync<DepartmentDetails>()).IsActive);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "HR-8")]
    public async Task An_assignment_that_ends_later_still_keeps_its_department_open()
    {
        var department = await NewDepartmentAsync();
        var assignment = await AssignAsync(department.DepartmentId, await HireAsync("ACTIVE"));
        await EndAssignmentAsync(assignment, Today.AddDays(30));

        await (await CloseAsync(department)).AssertProblemAsync(HttpStatusCode.Conflict, "department_has_staff");
    }

    [Fact]
    [Trait("Rule", "HR-8")]
    public async Task Closing_a_department_waits_for_an_assignment_being_saved_and_is_then_refused()
    {
        var department = await NewDepartmentAsync();
        var employment = await HireAsync("ACTIVE");

        // An assignment to the department, not yet committed, as HR's command holds it.
        await using var connection = new NpgsqlConnection(api.ConnectionString);
        await connection.OpenAsync(Cancel);
        await using var assigning = await connection.BeginTransactionAsync(Cancel);
        await using (var command = new NpgsqlCommand(AssignSql, connection, assigning))
        {
            command.Parameters.Add(new NpgsqlParameter { Value = employment });
            command.Parameters.Add(new NpgsqlParameter { Value = department.DepartmentId });
            await command.ExecuteNonQueryAsync(Cancel);
        }
        var closing = CloseAsync(department);
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (await api.QueryAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'") < 1)
        {
            Assert.False(closing.IsCompleted || DateTime.UtcNow > deadline, "Closing the department didn't wait for the assignment.");
            await Task.Delay(20, Cancel);
        }
        await assigning.CommitAsync(Cancel);

        await (await closing).AssertProblemAsync(HttpStatusCode.Conflict, "department_has_staff");
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today); // the API's today; the database's clock is UTC

    private Task EndAssignmentAsync(int assignment, DateOnly lastDay) =>
        api.ExecuteAsync("UPDATE hr.assignment SET ends_on = $2 WHERE assignment_id = $1", assignment, lastDay);

    private const string AssignSql =
        """
        INSERT INTO hr.assignment (employment_id, department_id, position_id, starts_on)
        VALUES ($1, $2, (SELECT min(position_id) FROM hr.position), current_date - 30) RETURNING assignment_id
        """;

    private async Task<DepartmentDetails> NewDepartmentAsync() =>
        await (await admin.PostAsJsonAsync("/api/departments", new DepartmentRequest(NewCode(), NewCode(), null, null, null), Cancel)).ReadAsync<DepartmentDetails>();

    private Task<HttpResponseMessage> CloseAsync(DepartmentDetails department) =>
        admin.PostAsync($"/api/departments/{department.DepartmentId}/deactivate", null, Cancel);

    /// <summary>A new employee, hired 60 days ago. Returns the employment's id.</summary>
    private async Task<int> HireAsync(string status) => await api.QueryAsync<int>(
        "SELECT employment_id FROM hr.employment WHERE employee_id = $1",
        await api.CreateEmployeeAsync(status == "ACTIVE", status, DateOnly.FromDateTime(DateTime.Today).AddDays(-60)));

    private Task<int> AssignAsync(int departmentId, int employmentId) => api.QueryAsync<int>(AssignSql, employmentId, departmentId);

    private static string NewCode() => $"D{Random.Shared.Next(100_000_000):D8}";

    [Fact]
    [Trait("Rule", "CORE-5")]
    public async Task An_items_unit_can_change_only_while_nothing_refers_to_it()
    {
        var code = $"T-{Random.Shared.Next(1_000_000):D6}";
        var item = await (await admin.PostAsJsonAsync("/api/items", Item(code), Cancel)).ReadAsync<ItemDetails>();

        var unused = await admin.PutAsJsonAsync($"/api/items/{item.ItemId}", Item(code, "KG"), Cancel);
        await admin.PostWithKeyAsync("/api/stock/adjustments", new { locationId = 1, itemId = item.ItemId, countedQuantity = 3, reason = "Opening stock" });
        var withStock = await admin.PutAsJsonAsync($"/api/items/{item.ItemId}", Item(code, "PIECE"), Cancel);
        var renamed = await admin.PutAsJsonAsync($"/api/items/{item.ItemId}", Item(code, "KG") with { ItemName = "Oak leg, oiled" }, Cancel);

        var changed = await unused.ReadAsync<ItemDetails>();
        Assert.Equal(("KG", "Kilogram"), (changed.UnitCode, changed.UnitLabel));
        await withStock.AssertProblemAsync(HttpStatusCode.Conflict, "item_unit_in_use");
        Assert.Equal("Oak leg, oiled", (await renamed.ReadAsync<ItemDetails>()).ItemName); // the rest can still change
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "CORE-5")]
    public async Task Any_row_that_refers_to_an_item_fixes_its_unit()
    {
        var code = $"T-{Random.Shared.Next(1_000_000):D6}";
        var item = await (await admin.PostAsJsonAsync("/api/items", Item(code), Cancel)).ReadAsync<ItemDetails>();
        await api.ExecuteAsync(
            "INSERT INTO purchasing.item_supplier (item_id, supplier_id, unit_price, currency_code, lead_time_days) VALUES ($1, 1, 10, 'TRY', 5)", item.ItemId);

        var response = await admin.PutAsJsonAsync($"/api/items/{item.ItemId}", Item(code, "KG"), Cancel);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "item_unit_in_use");
    }

    /// <summary>A finished good made in production, counted in pieces, with or without serial numbers.</summary>
    private static ItemRequest MadeItem(string code, bool serialized) =>
        new(code, "Oak table", null, "FINISHED_GOOD", "PIECE", false, true, false, false, serialized, 4200m, null, null, 21);

    [Fact]
    [Trait("Rule", "CORE-11")]
    public async Task A_serial_numbered_item_cant_be_purchasable()
    {
        var code = $"T-{Random.Shared.Next(1_000_000):D6}";
        var bought = await (await admin.PostAsJsonAsync("/api/items", Item(code), Cancel)).ReadAsync<ItemDetails>();

        var added = await admin.PostAsJsonAsync("/api/items", Item($"{code}S") with { IsSerialized = true }, Cancel);
        var changed = await admin.PutAsJsonAsync($"/api/items/{bought.ItemId}", Item(code) with { IsSerialized = true }, Cancel);

        await added.AssertProblemAsync(HttpStatusCode.BadRequest, "serialized_item_not_purchasable");
        await changed.AssertProblemAsync(HttpStatusCode.BadRequest, "serialized_item_not_purchasable");
        Assert.False((await admin.GetFromJsonAsync<ItemDetails>($"/api/items/{bought.ItemId}", Cancel))!.IsSerialized);
    }

    [Fact]
    [Trait("Rule", "CORE-11")]
    public async Task Whether_an_item_has_serial_numbers_can_change_only_while_nothing_refers_to_it()
    {
        var code = $"T-{Random.Shared.Next(1_000_000):D6}";
        var item = await (await admin.PostAsJsonAsync("/api/items", MadeItem(code, serialized: false), Cancel)).ReadAsync<ItemDetails>();

        var unused = await admin.PutAsJsonAsync($"/api/items/{item.ItemId}", MadeItem(code, serialized: true), Cancel);
        await api.ExecuteAsync(
            "INSERT INTO purchasing.item_supplier (item_id, supplier_id, unit_price, currency_code, lead_time_days) VALUES ($1, 1, 10, 'TRY', 5)", item.ItemId);
        var used = await admin.PutAsJsonAsync($"/api/items/{item.ItemId}", MadeItem(code, serialized: false), Cancel);
        var renamed = await admin.PutAsJsonAsync($"/api/items/{item.ItemId}", MadeItem(code, serialized: true) with { ItemName = "Oak table, oiled" }, Cancel);

        Assert.True((await unused.ReadAsync<ItemDetails>()).IsSerialized);
        await used.AssertProblemAsync(HttpStatusCode.Conflict, "item_serialized_in_use");
        Assert.Equal("Oak table, oiled", (await renamed.ReadAsync<ItemDetails>()).ItemName); // the rest can still change
    }

    [Fact]
    [Trait("Rule", "CORE-11")]
    public async Task An_item_with_stock_doesnt_start_having_serial_numbers()
    {
        var code = $"T-{Random.Shared.Next(1_000_000):D6}";
        var item = await (await admin.PostAsJsonAsync("/api/items", MadeItem(code, serialized: false), Cancel)).ReadAsync<ItemDetails>();
        await admin.PostWithKeyAsync("/api/stock/adjustments", new { locationId = 1, itemId = item.ItemId, countedQuantity = 3, reason = "Opening stock" });

        var response = await admin.PutAsJsonAsync($"/api/items/{item.ItemId}", MadeItem(code, serialized: true), Cancel);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "item_serialized_in_use");
        await api.AssertConsistentAsync();
    }

    public static TheoryData<ItemRequest, string> InvalidItems() => new()
    {
        { Item("T-X1") with { IsPurchasable = false }, "item_needs_role" },
        { Item("T-X2", sellable: true), "sellable_item_needs_price" },
        { Item("T-X3", unit: "BARREL"), "unknown_unit" },
        { Item("T-X4") with { CategoryCode = "GADGET" }, "unknown_item_category" },
    };

    [Theory]
    [MemberData(nameof(InvalidItems))]
    public async Task An_invalid_item_is_refused(ItemRequest item, string code)
    {
        var response = await admin.PostAsJsonAsync("/api/items", item, Cancel);

        await response.AssertProblemAsync(HttpStatusCode.BadRequest, code);
    }

    [Fact]
    public async Task Reference_lists_come_in_the_callers_language()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/units");
        request.Headers.Add("Accept-Language", "tr-TR");

        var units = await (await admin.SendAsync(request, Cancel)).ReadAsync<UnitDetails[]>();
        var categories = await admin.GetFromJsonAsync<CategoryDetails[]>("/api/item-categories", Cancel);

        Assert.Contains(new UnitDetails("PIECE", "Adet", false), units);
        Assert.Contains(new UnitDetails("KG", "Kilogram", true), units);
        Assert.Contains(new CategoryDetails("RAW_MATERIAL", "Raw material"), categories!);
    }

    [Fact]
    public async Task HR_hires_changes_and_lets_go_of_an_employee_through_IEmployees()
    {
        var hr = api.LoginAs(ErpRoles.HR);

        var hired = await (await hr.PostAsJsonAsync("/test/employees", new EmployeeDetails("Deniz", "Aksoy", $"deniz{Random.Shared.Next(1_000_000)}@example.com", null), Cancel))
            .ReadAsync<CreatedEmployee>();
        await api.ExecuteAsync("INSERT INTO hr.employment (employee_id, hired_on, status) VALUES ($1, CURRENT_DATE - 1, 'ACTIVE')", hired.Id);
        var changed = await hr.PutAsJsonAsync($"/test/employees/{hired.Id}", new EmployeeDetails("Deniz", "Aksoy Kaya", null, "+90 555 000 00 00"), Cancel);
        var (_, client) = await api.CreateUserAsync(hired.Id, ErpRoles.Production);
        var signedIn = await client.GetAsync("/api/auth/me", Cancel);
        var left = await hr.PostAsync($"/test/employees/{hired.Id}/active/false", null, Cancel);
        var view = await hr.GetFromJsonAsync<EmployeeView>($"/api/employees/{hired.Id}", Cancel);
        var login = await api.Anonymous().PostAsJsonAsync("/api/auth/login", new { userName = $"user{hired.Id}", password = ErpApi.Password }, Cancel);
        await hr.PostAsync($"/test/employees/{hired.Id}/active/true", null, Cancel);

        Assert.Matches(@"^E-\d{4}$", hired.EmployeeNo);
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, signedIn.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, left.StatusCode);
        Assert.Equal(("Aksoy Kaya", false), (view!.LastName, view.IsActive));
        await login.AssertProblemAsync(HttpStatusCode.Forbidden, "employee_not_active");
        Assert.True((await hr.GetFromJsonAsync<EmployeeView>($"/api/employees/{hired.Id}", Cancel))!.IsActive);
    }

    [Fact]
    [Trait("Rule", "CORE-9")]
    public async Task The_last_Admins_employee_cant_be_let_go()
    {
        // In this class's database the development admin is the only Admin.
        var response = await api.LoginAs(ErpRoles.HR).PostAsync("/test/employees/1/active/false", null, Cancel);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "last_admin");
        Assert.True((await admin.GetFromJsonAsync<EmployeeView>("/api/employees/1", Cancel))!.IsActive);
    }

    [Fact]
    public async Task Employees_are_listed_and_found_by_name()
    {
        var found = await admin.GetFromJsonAsync<Paged<EmployeeView>>("/api/employees?search=yılmaz", Cancel);
        var missing = await admin.GetAsync("/api/employees/99999", Cancel);

        Assert.Contains(found!.Items, employee => employee.EmployeeNo == "E-0001");
        await missing.AssertProblemAsync(HttpStatusCode.NotFound, "employee_not_found");
    }
}
