using System.Net;
using Erp.IntegrationTests.Foundation.TestApi;
using Erp.IntegrationTests.Infrastructure;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Foundation;

/// <summary>
/// Who may call what: each policy's roles, and the command runner's check that the caller is an active
/// employee (CORE-2, HR-9). Uses the test-only endpoints in TestApi.
/// </summary>
public sealed class AuthorizationTests(ErpApi api) : IClassFixture<ErpApi>
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    // backend-plan.md, "Who can do what". Admin may do everything.
    private static readonly Dictionary<string, string[]> Allowed = new()
    {
        ["admin"] = [ErpRoles.Admin],
        ["write-sales"] = [ErpRoles.Sales, ErpRoles.Admin],
        ["write-purchasing"] = [ErpRoles.Purchasing, ErpRoles.Admin],
        ["write-manufacturing"] = [ErpRoles.Production, ErpRoles.Admin],
        ["write-hr"] = [ErpRoles.HR, ErpRoles.Admin],
        ["write-inventory"] = [ErpRoles.Production, ErpRoles.Purchasing, ErpRoles.Admin],
        ["read-salaries"] = [ErpRoles.HR, ErpRoles.Admin], // CORE-8
    };

    public static TheoryData<string, string> PolicyAndRole() =>
        [.. Allowed.Keys.SelectMany(policy => ErpRoles.All.Select(role => (policy, role)))];

    [Theory]
    [MemberData(nameof(PolicyAndRole))]
    public async Task Policy_lets_in_only_its_roles(string policy, string role)
    {
        var response = await api.LoginAs(role).PostAsync($"/test/policies/{policy}", null, Cancel);

        if (Allowed[policy].Contains(role))
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }
        else
        {
            await response.AssertProblemAsync(HttpStatusCode.Forbidden, "forbidden");
        }
    }

    [Fact]
    public async Task Account_without_roles_reads_but_passes_no_policy()
    {
        var (_, client) = await api.CreateUserAsync();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me", Cancel)).StatusCode);
        foreach (var policy in Allowed.Keys)
        {
            await (await client.PostAsync($"/test/policies/{policy}", null, Cancel)).AssertProblemAsync(HttpStatusCode.Forbidden, "forbidden");
        }
    }

    [Theory]
    [InlineData(ErpRoles.Admin, 1)]
    [InlineData(ErpRoles.Production, 3)]
    [InlineData(ErpRoles.HR, 6)]
    public async Task Command_records_the_signed_in_employee(string role, int employeeId)
    {
        var response = await api.LoginAs(role).PostWithKeyAsync("/test/departments", new NewDepartment($"BY{employeeId}", $"By employee {employeeId}"));

        Assert.Equal(employeeId, (await response.ReadAsync<DepartmentCreated>()).CreatedBy);
    }

    [Theory]
    [InlineData("INACT1", "UPDATE core.employee SET is_active = false WHERE employee_id = $1")]
    [InlineData("INACT2", "UPDATE hr.employment SET status = 'ON_LEAVE' WHERE employee_id = $1")]
    [InlineData("INACT3", "UPDATE hr.employment SET status = 'SUSPENDED' WHERE employee_id = $1")]
    [Trait("Rule", "CORE-2")]
    [Trait("Rule", "HR-9")]
    public async Task Employee_made_inactive_after_signing_in_records_nothing_more(string code, string change)
    {
        var (user, client) = await api.CreateUserAsync(ErpRoles.Admin);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me", Cancel)).StatusCode); // signed in while active

        await api.ExecuteAsync(change, user.EmployeeId);
        var write = await client.PostWithKeyAsync("/test/departments", new NewDepartment(code, "Inactive writer"));

        await write.AssertProblemAsync(HttpStatusCode.Forbidden, "employee_not_active");
        Assert.Equal(0, await api.QueryAsync<long>("SELECT count(*) FROM core.department WHERE department_code = $1", code));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me", Cancel)).StatusCode); // reads go on until the token expires
    }

    [Fact]
    public async Task Request_sent_again_gets_its_saved_response_after_the_employee_became_inactive()
    {
        var (user, client) = await api.CreateUserAsync(ErpRoles.Admin);
        var key = Guid.NewGuid();
        var first = await client.PostWithKeyAsync("/test/departments", new NewDepartment("REPLAY", "Replay"), key);

        await api.ExecuteAsync("UPDATE core.employee SET is_active = false WHERE employee_id = $1", user.EmployeeId);
        var again = await client.PostWithKeyAsync("/test/departments", new NewDepartment("REPLAY", "Replay"), key);

        // The replay records nothing new, so it isn't refused: the client learns its first request went through.
        Assert.Equal(await first.ReadAsync<DepartmentCreated>(), await again.ReadAsync<DepartmentCreated>());
    }
}
