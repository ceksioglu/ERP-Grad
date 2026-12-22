using System.Net;
using System.Net.Http.Json;
using Erp.Core.Features.Users;
using Erp.IntegrationTests.Infrastructure;
using Erp.Shared.Queries;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Core;

/// <summary>Admins manage accounts: create, roles, password reset, lock and unlock. Changes end the account's tokens.</summary>
public sealed class UserAdminTests(ErpApi api) : IClassFixture<ErpApi>
{
    private readonly HttpClient admin = api.LoginAs(ErpRoles.Admin);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private Task<long> CountAccountsAsync() => api.QueryAsync<long>("SELECT count(*) FROM auth.user");

    [Fact]
    public async Task Admin_creates_an_account_that_signs_in_as_its_employee()
    {
        var employeeId = await api.CreateEmployeeAsync();

        var response = await admin.PostAsJsonAsync("/api/users", new NewUser("new.user", employeeId, "Start-password-1", ["production", "HR"]), Cancel);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.ReadAsync<UserDetails>();
        Assert.Equal($"/api/users/{created.UserId}", response.Headers.Location?.AbsolutePath);
        Assert.Equal([ErpRoles.Production, ErpRoles.HR], created.Roles); // spelled as ErpRoles spells them
        Assert.False(created.Locked);
        var me = await api.SignedIn("new.user", "Start-password-1").GetFromJsonAsync<UserDetails>("/api/auth/me", Cancel);
        Assert.Equal(employeeId, me!.EmployeeId);
    }

    [Theory]
    [InlineData(ErpRoles.Sales)]
    [InlineData(ErpRoles.HR)]
    public async Task Only_admins_see_and_manage_accounts(string role)
    {
        var client = api.LoginAs(role);

        var list = await client.GetAsync("/api/users", Cancel);
        var create = await client.PostAsJsonAsync("/api/users", new NewUser("sneaky", 5, "Start-password-1", [ErpRoles.Admin]), Cancel);
        var promote = await client.PutAsJsonAsync("/api/users/2/roles", new RolesRequest([ErpRoles.Admin]), Cancel);

        await list.AssertProblemAsync(HttpStatusCode.Forbidden, "forbidden");
        await create.AssertProblemAsync(HttpStatusCode.Forbidden, "forbidden");
        await promote.AssertProblemAsync(HttpStatusCode.Forbidden, "forbidden");
    }

    public static TheoryData<string, int?, string, string[], HttpStatusCode, string> InvalidAccounts() => new()
    {
        { "valid.name", 99_999, "Start-password-1", [], HttpStatusCode.BadRequest, "unknown_employee" },
        { "valid.name", null, "Start-password-1", ["Boss"], HttpStatusCode.BadRequest, "unknown_role" },
        { "valid.name", null, "Short-1", [], HttpStatusCode.BadRequest, "password_too_weak" },
        { "valid.name", null, "no-upper-case-1", [], HttpStatusCode.BadRequest, "password_too_weak" },
        { "valid.name", null, "No-digits-here", [], HttpStatusCode.BadRequest, "password_too_weak" },
        { "ayşe.demir", null, "Start-password-1", [], HttpStatusCode.BadRequest, "invalid_username" },
        { "with space", null, "Start-password-1", [], HttpStatusCode.BadRequest, "invalid_username" },
        { "Admin", null, "Start-password-1", [], HttpStatusCode.Conflict, "username_taken" }, // usernames ignore case
        { "valid.name", 1, "Start-password-1", [], HttpStatusCode.Conflict, "employee_has_account" }, // E-0001 is admin's
    };

    [Theory]
    [MemberData(nameof(InvalidAccounts))]
    public async Task Invalid_account_is_rejected_and_nothing_is_saved(
        string userName, int? employeeId, string password, string[] roles, HttpStatusCode status, string code)
    {
        var before = await CountAccountsAsync();

        var response = await admin.PostAsJsonAsync("/api/users", new NewUser(userName, employeeId ?? await api.CreateEmployeeAsync(), password, roles), Cancel);

        await response.AssertProblemAsync(status, code);
        Assert.Equal(before, await CountAccountsAsync());
    }

    [Fact]
    public async Task Missing_fields_are_named_in_the_callers_language()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/users") { Content = JsonContent.Create(new { employeeId = 5 }) };
        request.Headers.Add("Accept-Language", "tr-TR");

        var response = await admin.SendAsync(request, Cancel);

        var problem = await response.AssertProblemAsync(HttpStatusCode.BadRequest, "invalid_request");
        var errors = problem.GetProperty("errors");
        Assert.Equal("userName zorunludur.", errors.GetProperty("userName")[0].GetString());
        Assert.True(errors.TryGetProperty("password", out _), errors.GetRawText());
        Assert.True(errors.TryGetProperty("roles", out _), errors.GetRawText());
    }

    [Fact]
    public async Task Ten_accounts_for_one_employee_at_once_create_one()
    {
        var employeeId = await api.CreateEmployeeAsync();

        var responses = await Http.ParallelAsync(10, number =>
            admin.PostAsJsonAsync("/api/users", new NewUser($"race{number}", employeeId, "Start-password-1", []), Cancel));

        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
        foreach (var response in responses.Where(response => response.StatusCode != HttpStatusCode.Created))
        {
            await response.AssertProblemAsync(HttpStatusCode.Conflict, "employee_has_account");
        }
        Assert.Equal(1, await api.QueryAsync<long>("SELECT count(*) FROM auth.user WHERE employee_id = $1", employeeId));
    }

    [Fact]
    public async Task Ten_accounts_with_one_username_at_once_create_one()
    {
        var employees = new List<int>();
        for (var i = 0; i < 10; i++)
        {
            employees.Add(await api.CreateEmployeeAsync());
        }

        var responses = await Http.ParallelAsync(10, number =>
            admin.PostAsJsonAsync("/api/users", new NewUser("same.name", employees[number - 1], "Start-password-1", []), Cancel));

        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
        foreach (var response in responses.Where(response => response.StatusCode != HttpStatusCode.Created))
        {
            await response.AssertProblemAsync(HttpStatusCode.Conflict, "username_taken");
        }
    }

    [Fact]
    public async Task Changing_roles_ends_the_accounts_tokens_and_its_next_login_has_the_new_roles()
    {
        var (user, client) = await api.CreateUserAsync(ErpRoles.Sales);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me", Cancel)).StatusCode);

        var response = await admin.PutAsJsonAsync($"/api/users/{user.UserId}/roles", new RolesRequest(["Production", "hr", "Production"]), Cancel);

        Assert.Equal([ErpRoles.Production, ErpRoles.HR], (await response.ReadAsync<UserDetails>()).Roles);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me", Cancel)).StatusCode);
        var again = await api.SignedIn(user.UserName, ErpApi.Password).GetFromJsonAsync<UserDetails>("/api/auth/me", Cancel);
        Assert.Equal([ErpRoles.Production, ErpRoles.HR], again!.Roles);
    }

    [Fact]
    public async Task Setting_the_same_roles_again_keeps_the_accounts_tokens()
    {
        var (user, client) = await api.CreateUserAsync(ErpRoles.Sales);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me", Cancel)).StatusCode);

        (await admin.PutAsJsonAsync($"/api/users/{user.UserId}/roles", new RolesRequest([ErpRoles.Sales]), Cancel)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me", Cancel)).StatusCode);
    }

    [Fact]
    public async Task Admin_cannot_lock_themselves_or_take_away_their_own_Admin_role()
    {
        var me = await admin.GetFromJsonAsync<UserDetails>("/api/auth/me", Cancel);

        var locking = await admin.PostAsync($"/api/users/{me!.UserId}/lock", null, Cancel);
        var demoting = await admin.PutAsJsonAsync($"/api/users/{me.UserId}/roles", new RolesRequest([ErpRoles.Sales]), Cancel);

        await locking.AssertProblemAsync(HttpStatusCode.Conflict, "cannot_lock_own_account");
        await demoting.AssertProblemAsync(HttpStatusCode.Conflict, "cannot_remove_own_admin_role");
    }

    [Fact]
    public async Task Locked_account_loses_its_tokens_and_cannot_sign_in_until_unlocked()
    {
        var (user, client) = await api.CreateUserAsync(ErpRoles.Sales);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me", Cancel)).StatusCode);

        var locked = await (await admin.PostAsync($"/api/users/{user.UserId}/lock", null, Cancel)).ReadAsync<UserDetails>();

        Assert.True(locked.Locked);
        Assert.Null(locked.LockedUntil); // until an Admin unlocks it
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me", Cancel)).StatusCode);
        var login = await api.Anonymous().PostAsJsonAsync("/api/auth/login", new { userName = user.UserName, password = ErpApi.Password }, Cancel);
        await login.AssertProblemAsync(HttpStatusCode.Forbidden, "account_locked");

        var unlocked = await (await admin.PostAsync($"/api/users/{user.UserId}/unlock", null, Cancel)).ReadAsync<UserDetails>();

        Assert.False(unlocked.Locked);
        Assert.Equal(HttpStatusCode.OK, (await api.SignedIn(user.UserName, ErpApi.Password).GetAsync("/api/auth/me", Cancel)).StatusCode);
    }

    [Fact]
    public async Task Reset_password_ends_the_accounts_tokens()
    {
        var (user, client) = await api.CreateUserAsync(ErpRoles.Sales);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me", Cancel)).StatusCode);

        var weak = await admin.PostAsJsonAsync($"/api/users/{user.UserId}/reset-password", new PasswordRequest("weak"), Cancel);
        var reset = await admin.PostAsJsonAsync($"/api/users/{user.UserId}/reset-password", new PasswordRequest("Reset-password-1"), Cancel);

        await weak.AssertProblemAsync(HttpStatusCode.BadRequest, "password_too_weak");
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me", Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await api.SignedIn(user.UserName, "Reset-password-1").GetAsync("/api/auth/me", Cancel)).StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api/users/99999")]
    [InlineData("POST", "/api/users/99999/lock")]
    [InlineData("POST", "/api/users/99999/unlock")]
    public async Task Unknown_account_is_not_found(string method, string path)
    {
        var response = await admin.SendAsync(new HttpRequestMessage(new HttpMethod(method), path), Cancel);

        await response.AssertProblemAsync(HttpStatusCode.NotFound, "user_not_found");
    }

    [Fact]
    public async Task Accounts_are_listed_by_username_a_page_at_a_time()
    {
        var all = await admin.GetFromJsonAsync<Paged<UserDetails>>("/api/users?pageSize=200", Cancel);
        var second = await admin.GetFromJsonAsync<Paged<UserDetails>>("/api/users?page=2&pageSize=2", Cancel);
        var tooBig = await admin.GetAsync("/api/users?pageSize=500", Cancel);

        Assert.Equal((2, 2, all!.Total), (second!.Page, second.PageSize, second.Total));
        Assert.Equal(all.Items.Skip(2).Take(2).Select(user => user.UserId), second.Items.Select(user => user.UserId));
        Assert.True(all.Total >= DevelopmentUsersCount);
        await tooBig.AssertProblemAsync(HttpStatusCode.BadRequest, "invalid_request");
    }

    [Fact]
    [Trait("Rule", "CORE-2")]
    public async Task Accounts_say_whether_their_employee_is_active()
    {
        var (active, _) = await api.CreateUserAsync(ErpRoles.Sales);
        var (onLeave, _) = await api.CreateUserAsync(await api.CreateEmployeeAsync(isActive: false, employmentStatus: "ON_LEAVE"), ErpRoles.Sales);
        var (left, _) = await api.CreateUserAsync(ErpRoles.Sales);
        await api.ExecuteAsync("UPDATE core.employee SET is_active = false WHERE employee_id = $1", left.EmployeeId);
        await api.ExecuteAsync("UPDATE hr.employment SET status = 'TERMINATED', left_on = current_date, leaving_reason = 'RESIGNED' WHERE employee_id = $1", left.EmployeeId);
        var (notStarted, _) = await api.CreateUserAsync(await api.CreateEmployeeAsync(hiredOn: DateOnly.FromDateTime(DateTime.Today).AddDays(7)), ErpRoles.Sales);

        var all = await admin.GetFromJsonAsync<Paged<UserDetails>>("/api/users?pageSize=200", Cancel);
        var one = await admin.GetFromJsonAsync<UserDetails>($"/api/users/{left.UserId}", Cancel);

        var listed = all!.Items.ToDictionary(user => user.UserId, user => user.EmployeeActive);
        Assert.Equal(
            (true, false, false, false),
            (listed[active.UserId], listed[onLeave.UserId], listed[left.UserId], listed[notStarted.UserId]));
        Assert.False(one!.EmployeeActive);
        Assert.True(active.EmployeeActive); // what create answers
    }

    private static int DevelopmentUsersCount => Erp.Core.Accounts.DevelopmentUsers.All.Count;
}
