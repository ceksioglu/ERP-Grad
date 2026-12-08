using System.Net;
using System.Net.Http.Json;
using Erp.IntegrationTests.Foundation.TestApi;
using Erp.IntegrationTests.Infrastructure;
using Erp.Shared.Commands;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Foundation;

/// <summary>
/// The command runner: one transaction across modules, Idempotency-Key replays, and retries on deadlock.
/// Uses the test-only endpoints in TestApi, which write real core and inventory rows.
/// </summary>
public sealed class CommandRunnerTests(ErpApi api) : IClassFixture<ErpApi>
{
    private readonly HttpClient client = api.LoginAs(ErpRoles.Admin);

    private static NewDepartment Department(string code) => new(code, $"Test {code}");

    private Task<long> CountDepartmentsAsync(string code) =>
        api.QueryAsync<long>("SELECT count(*) FROM core.department WHERE department_code = $1", code);

    [Fact]
    public async Task Posting_action_without_a_key_is_rejected_and_saves_nothing()
    {
        var response = await client.PostAsJsonAsync("/test/posted-departments", Department("NOKEY"), TestContext.Current.CancellationToken);

        await response.AssertProblemAsync(HttpStatusCode.BadRequest, "idempotency_key_required");
        Assert.Equal(0, await CountDepartmentsAsync("NOKEY"));
    }

    [Theory]
    [InlineData("not-a-uuid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task Key_that_is_not_a_uuid_is_rejected(string key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/test/posted-departments") { Content = JsonContent.Create(Department("BADKEY")) };
        request.Headers.Add(IdempotencyKey.HeaderName, key);

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        await response.AssertProblemAsync(HttpStatusCode.BadRequest, "idempotency_key_invalid");
    }

    [Fact]
    public async Task Same_key_sent_twice_posts_once_and_returns_the_first_response()
    {
        var key = Guid.NewGuid();

        var first = await client.PostWithKeyAsync("/test/posted-departments", Department("TWICE"), key);
        var second = await client.PostWithKeyAsync("/test/posted-departments", Department("TWICE"), key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.Equal(await first.ReadAsync<DepartmentCreated>(), await second.ReadAsync<DepartmentCreated>());
        Assert.False(first.Headers.Contains(IdempotencyKey.ReplayedHeaderName));
        Assert.Equal("true", Assert.Single(second.Headers.GetValues(IdempotencyKey.ReplayedHeaderName)));
        Assert.Equal(1, await CountDepartmentsAsync("TWICE"));
        Assert.Equal(201, await api.QueryAsync<int>("SELECT response_status FROM api.idempotency_key WHERE key = $1", key));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Same_key_with_a_different_request_is_a_conflict()
    {
        var key = Guid.NewGuid();
        await client.PostWithKeyAsync("/test/posted-departments", Department("FIRSTREQ"), key);

        var response = await client.PostWithKeyAsync("/test/posted-departments", Department("OTHERREQ"), key, language: "tr-TR");

        var problem = await response.AssertProblemAsync(HttpStatusCode.Conflict, "idempotency_key_conflict");
        Assert.Contains("farklı bir istek", problem.GetProperty("title").GetString());
        Assert.Equal(0, await CountDepartmentsAsync("OTHERREQ"));
    }

    [Fact]
    public async Task Same_key_from_another_employee_is_a_conflict_not_a_replay()
    {
        var key = Guid.NewGuid();
        await client.PostWithKeyAsync("/test/posted-departments", Department("MINE"), key);

        var response = await api.LoginAs(ErpRoles.Sales).PostWithKeyAsync("/test/posted-departments", Department("MINE"), key);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "idempotency_key_conflict");
    }

    [Fact]
    public async Task Twenty_requests_with_the_same_key_at_once_post_once()
    {
        var key = Guid.NewGuid();

        var responses = await Http.ParallelAsync(20, _ => client.PostWithKeyAsync("/test/posted-departments", Department("RACE"), key));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.Created, response.StatusCode));
        var created = await Task.WhenAll(responses.Select(response => response.ReadAsync<DepartmentCreated>()));
        Assert.Single(created.Distinct());
        Assert.Equal(1, await CountDepartmentsAsync("RACE"));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Ordinary_write_works_without_a_key_and_honors_one_when_sent()
    {
        var withoutKey = await client.PostAsJsonAsync("/test/departments", Department("OPT1"), TestContext.Current.CancellationToken);
        var key = Guid.NewGuid();
        await client.PostWithKeyAsync("/test/departments", Department("OPT2"), key);
        var replay = await client.PostWithKeyAsync("/test/departments", Department("OPT2"), key);

        Assert.Equal(HttpStatusCode.Created, withoutKey.StatusCode);
        Assert.True(replay.Headers.Contains(IdempotencyKey.ReplayedHeaderName));
        Assert.Equal(1, await CountDepartmentsAsync("OPT2"));
    }

    [Fact]
    public async Task Posting_without_signing_in_is_rejected()
    {
        var response = await api.Anonymous().PostWithKeyAsync("/test/posted-departments", Department("ANON"));

        await response.AssertProblemAsync(HttpStatusCode.Unauthorized, "unauthorized");
        Assert.Equal(0, await CountDepartmentsAsync("ANON"));
    }

    [Fact]
    public async Task Writes_in_two_modules_commit_together()
    {
        var response = await client.PostWithKeyAsync("/test/departments", new NewDepartment("BOTH", "Both modules", LocationCode: "LOC-BOTH"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(1, await CountDepartmentsAsync("BOTH"));
        Assert.Equal(1, await api.QueryAsync<long>("SELECT count(*) FROM inventory.stock_location WHERE location_code = 'LOC-BOTH'"));
    }

    [Fact]
    public async Task Failed_command_rolls_back_every_module_and_saves_no_key()
    {
        var key = Guid.NewGuid();

        var response = await client.PostWithKeyAsync("/test/departments", new NewDepartment("FAIL", "Fails", LocationCode: "LOC-FAIL", FailAfterWriting: true), key);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "constraint_violation");
        Assert.Equal(0, await CountDepartmentsAsync("FAIL"));
        Assert.Equal(0, await api.QueryAsync<long>("SELECT count(*) FROM inventory.stock_location WHERE location_code = 'LOC-FAIL'"));
        Assert.Equal(0, await api.QueryAsync<long>("SELECT count(*) FROM api.idempotency_key WHERE key = $1", key));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Deadlocked_command_is_run_again_and_both_succeed()
    {
        var pair = Guid.NewGuid().ToString();

        var responses = await Http.ParallelAsync(2, number => client.PostAsJsonAsync("/test/locks",
            number == 1 ? new LockDepartments(1, 2, pair) : new LockDepartments(2, 1, pair), TestContext.Current.CancellationToken));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        var attempts = await Task.WhenAll(responses.Select(response => response.ReadAsync<int>()));
        Assert.Equal([1, 2], attempts.Order()); // PostgreSQL cancelled one; the runner ran it a second time
    }
}
