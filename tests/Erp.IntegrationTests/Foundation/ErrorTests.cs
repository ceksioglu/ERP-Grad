using System.Net;
using System.Net.Http.Json;
using Erp.IntegrationTests.Foundation.TestApi;
using Erp.IntegrationTests.Infrastructure;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Foundation;

/// <summary>Database constraint violations and validation failures become translated ProblemDetails with a code.</summary>
public sealed class ErrorTests(ErpApi api) : IClassFixture<ErpApi>
{
    private readonly HttpClient client = api.LoginAs(ErpRoles.Admin);

    private Task<HttpResponseMessage> RunSqlAsync(string sql, string language = "en-US") =>
        client.PostWithKeyAsync("/test/sql", new RunSql(sql), language: language);

    [Theory]
    [InlineData("en-US", "Another department already has this code.")]
    [InlineData("tr-TR", "Bu kod başka bir departmana ait.")]
    public async Task Constraint_violation_gets_its_module_error_in_the_callers_language(string language, string title)
    {
        // URT is a department in the sample data.
        var response = await client.PostWithKeyAsync("/test/departments", new NewDepartment("URT", $"Duplicate {language}"), language: language);

        var problem = await response.AssertProblemAsync(HttpStatusCode.Conflict, "department_code_taken");
        Assert.Equal(title, problem.GetProperty("title").GetString());
        Assert.Equal("core.department_department_code_key", problem.GetProperty("constraint").GetString()); // Development only
    }

    [Fact]
    public async Task Stock_going_negative_in_the_balance_trigger_is_insufficient_stock()
    {
        var before = await api.QueryAsync<decimal>("SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id = 1 AND item_id = 6");

        var response = await client.PostWithKeyAsync("/test/stock-movements", new PostMovement("ADJUSTMENT_OUT", LocationId: 1, ItemId: 6, Quantity: before + 1));

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "insufficient_stock");
        Assert.Equal(before, await api.QueryAsync<decimal>("SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id = 1 AND item_id = 6"));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Changing_a_posted_movement_is_record_is_final()
    {
        var response = await RunSqlAsync("UPDATE inventory.stock_movement SET reason = 'edited' WHERE movement_id = 1");

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "record_is_final");
    }

    [Fact]
    public async Task Foreign_key_with_an_entry_gets_its_error()
    {
        var response = await RunSqlAsync("INSERT INTO core.department (department_code, department_name, parent_department_id) VALUES ('ORPHAN', 'Orphan', 99999)");

        await response.AssertProblemAsync(HttpStatusCode.BadRequest, "parent_department_not_found");
    }

    [Theory]
    [InlineData("INSERT INTO api.idempotency_key (key, request_hash, response_status, created_by) VALUES (gen_random_uuid(), '\\x01', 200, 1)", "constraint_violation")]
    [InlineData("INSERT INTO api.idempotency_key (key, request_hash, response_status, created_by) VALUES (gen_random_uuid(), sha256('x'), 200, 99999)", "invalid_reference")]
    public async Task Constraint_without_an_entry_gets_a_generic_error(string sql, string code)
    {
        var response = await RunSqlAsync(sql, "tr-TR");

        var problem = await response.AssertProblemAsync(HttpStatusCode.Conflict, code);
        Assert.DoesNotContain("api.", problem.GetProperty("title").GetString());
    }

    [Theory]
    [InlineData("/test/validation/class")]
    [InlineData("/test/validation/record")]
    public async Task Validation_errors_are_translated_and_keyed_by_json_name(string url)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(new { lineNo = 0 }) };
        request.Headers.Add("Accept-Language", "tr-TR");

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        var problem = await response.AssertProblemAsync(HttpStatusCode.BadRequest, "invalid_request");
        Assert.Equal("İstek geçersiz.", problem.GetProperty("title").GetString());
        var errors = problem.GetProperty("errors");
        var raw = errors.GetRawText();
        Assert.True(errors.TryGetProperty("itemCode", out var itemCode), raw);
        Assert.True(errors.TryGetProperty("lineNo", out var lineNo), raw);
        Assert.Equal("itemCode zorunludur.", itemCode[0].GetString());
        Assert.Equal("lineNo, 1 ile 999 arasında olmalıdır.", lineNo[0].GetString());
    }

    [Theory]
    [InlineData("en-US", "email must be an email address.", "workEmail must be an email address.", "locationType has a value that isn't allowed.", "code has a value that isn't allowed.")]
    [InlineData("tr-TR", "email bir e-posta adresi olmalıdır.", "workEmail bir e-posta adresi olmalıdır.", "locationType izin verilmeyen bir değer içeriyor.", "code izin verilmeyen bir değer içeriyor.")]
    public async Task Every_validation_attribute_gets_its_shared_text(string language, string email, string workEmail, string locationType, string code)
    {
        // Not the message key ("Validation_EmailAddress") and not .NET's English ("... specified in AllowedValuesAttribute.").
        using var request = new HttpRequestMessage(HttpMethod.Post, "/test/validation/texts")
        {
            Content = JsonContent.Create(new { email = "nobody", workEmail = "nobody", locationType = "SHED", code = "NONE" }),
        };
        request.Headers.Add("Accept-Language", language);

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        var errors = (await response.AssertProblemAsync(HttpStatusCode.BadRequest, "invalid_request")).GetProperty("errors");
        Assert.Equal(
            (email, workEmail, locationType, code),
            (errors.GetProperty("email")[0].GetString(), errors.GetProperty("workEmail")[0].GetString(),
             errors.GetProperty("locationType")[0].GetString(), errors.GetProperty("code")[0].GetString()));
    }

    [Fact]
    public async Task Malformed_json_is_rejected_without_revealing_internal_names()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/test/validation/class")
        {
            Content = new StringContent("{\"itemCode\": \"X\", \"lineNo\": \"many\"}", System.Text.Encoding.UTF8, "application/json"),
        };

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        var problem = await response.AssertProblemAsync(HttpStatusCode.BadRequest, "invalid_request");
        Assert.DoesNotContain("Erp.", problem.GetProperty("errors").GetRawText());
        Assert.Equal("This value is invalid, or the JSON is malformed.", problem.GetProperty("errors").GetProperty("$.lineNo")[0].GetString());
    }
}
