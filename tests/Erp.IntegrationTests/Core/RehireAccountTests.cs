using System.Net;
using System.Net.Http.Json;
using Erp.Core.Features.Users;
using Erp.HR.Features;
using Erp.IntegrationTests.Infrastructure;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Core;

/// <summary>
/// CORE-10: a rehired employee's old account stays locked until an Admin unlocks it; coming back from leave or
/// suspension doesn't lock it. HR's part is SQL on hr.employment around IEmployees (POST /test/employees/{id}/active/...).
/// </summary>
public sealed class RehireAccountTests(ErpApi api) : IClassFixture<ErpApi>
{
    private readonly HttpClient hr = api.LoginAs(ErpRoles.HR);
    private readonly HttpClient admin = api.LoginAs(ErpRoles.Admin);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Rule", "CORE-10")]
    public async Task A_rehired_Admins_account_stays_locked_until_an_Admin_unlocks_it()
    {
        var (user, client) = await SignedInAsync(ErpRoles.Admin);
        await LeaveAsync(user.EmployeeId);

        await SetActiveAsync(user.EmployeeId, true);
        await StartPeriodAsync(user.EmployeeId);

        await (await LoginAsync(user)).AssertProblemAsync(HttpStatusCode.Forbidden, "account_locked");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/users", Cancel)).StatusCode); // a token from before they left
        var locked = await admin.GetFromJsonAsync<UserDetails>($"/api/users/{user.UserId}", Cancel);
        Assert.Equal((true, null), (locked!.Locked, locked.LockedUntil));
        Assert.Equal([ErpRoles.Admin], locked.Roles); // what the Admin checks before unlocking

        var unlocked = await admin.PostAsync($"/api/users/{user.UserId}/unlock", null, Cancel);

        Assert.False((await unlocked.ReadAsync<UserDetails>()).Locked);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(user)).StatusCode);
    }

    [Theory]
    [InlineData("ON_LEAVE")]
    [InlineData("SUSPENDED")]
    [Trait("Rule", "CORE-10")]
    public async Task Coming_back_from_leave_or_suspension_keeps_the_account_open(string status)
    {
        var (user, client) = await SignedInAsync(ErpRoles.Sales);
        await SetActiveAsync(user.EmployeeId, false);
        await SetStatusAsync(user.EmployeeId, status);
        await (await LoginAsync(user)).AssertProblemAsync(HttpStatusCode.Forbidden, "employee_not_active");

        await SetActiveAsync(user.EmployeeId, true);
        await SetStatusAsync(user.EmployeeId, "ACTIVE");

        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(user)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me", Cancel)).StatusCode); // from before: they sign in again
    }

    [Theory]
    [InlineData("left")]
    [InlineData("ON_LEAVE")]
    [InlineData("SUSPENDED")]
    [Trait("Rule", "CORE-2")]
    public async Task An_open_session_ends_when_HR_makes_the_employee_inactive(string how)
    {
        var (user, client) = await SignedInAsync(ErpRoles.Sales);
        var (_, colleague) = await SignedInAsync(ErpRoles.Sales);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/customers", Cancel)).StatusCode);
        var employment = $"/api/hr/employments/{user.EmployeeId}";
        var period = (await hr.GetFromJsonAsync<EmploymentPeriod[]>($"{employment}/history", Cancel))!.Single();

        var changed = how == "left"
            ? await hr.PostWithKeyAsync($"{employment}/separation",
                new SeparationRequest(DateOnly.FromDateTime(DateTime.Today), "RESIGNED", period.EmploymentId, period.Status, period.StatusEventId))
            : await hr.PostWithKeyAsync($"{employment}/status",
                new EmploymentStatusRequest(how, period.EmploymentId, period.Status, period.StatusEventId));

        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/customers", Cancel)).StatusCode);
        await (await LoginAsync(user)).AssertProblemAsync(HttpStatusCode.Forbidden, "employee_not_active");
        Assert.Equal(HttpStatusCode.OK, (await colleague.GetAsync("/api/customers", Cancel)).StatusCode);
    }

    [Fact]
    [Trait("Rule", "CORE-10")]
    public async Task An_earlier_rehire_doesnt_lock_the_account_again_after_leave()
    {
        var (user, _) = await SignedInAsync(ErpRoles.Sales);
        await LeaveAsync(user.EmployeeId);
        await SetActiveAsync(user.EmployeeId, true);
        await StartPeriodAsync(user.EmployeeId);
        await admin.PostAsync($"/api/users/{user.UserId}/unlock", null, Cancel);
        await SetActiveAsync(user.EmployeeId, false);
        await SetStatusAsync(user.EmployeeId, "ON_LEAVE");

        await SetActiveAsync(user.EmployeeId, true);
        await SetStatusAsync(user.EmployeeId, "ACTIVE");

        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(user)).StatusCode);
    }

    [Fact]
    [Trait("Rule", "CORE-10")]
    public async Task The_account_is_locked_even_if_the_new_period_is_added_first()
    {
        var (user, _) = await SignedInAsync(ErpRoles.HR);
        await LeaveAsync(user.EmployeeId);

        await StartPeriodAsync(user.EmployeeId);
        await SetActiveAsync(user.EmployeeId, true);

        await (await LoginAsync(user)).AssertProblemAsync(HttpStatusCode.Forbidden, "account_locked");
    }

    [Fact]
    public async Task Reactivating_someone_already_active_or_without_an_account_locks_nothing()
    {
        var (user, client) = await SignedInAsync(ErpRoles.Sales);
        var withoutAccount = await api.CreateEmployeeAsync();
        await LeaveAsync(withoutAccount);

        await SetActiveAsync(user.EmployeeId, true);
        await SetActiveAsync(withoutAccount, true);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me", Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(user)).StatusCode);
        Assert.True(await api.QueryAsync<bool>("SELECT is_active FROM core.employee WHERE employee_id = $1", withoutAccount));
    }

    /// <summary>A new employee with an account, and a client holding a token for it.</summary>
    private async Task<(UserDetails User, HttpClient Client)> SignedInAsync(string role)
    {
        var (user, client) = await api.CreateUserAsync(role);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me", Cancel)).StatusCode);
        return (user, client);
    }

    private Task<HttpResponseMessage> LoginAsync(UserDetails user) =>
        api.Anonymous().PostAsJsonAsync("/api/auth/login", new { userName = user.UserName, password = ErpApi.Password }, Cancel);

    private async Task SetActiveAsync(int employeeId, bool active) =>
        Assert.Equal(HttpStatusCode.NoContent, (await hr.PostAsync($"/test/employees/{employeeId}/active/{active}", null, Cancel)).StatusCode);

    /// <summary>HR-4: the employee becomes inactive and their period ends, yesterday.</summary>
    private async Task LeaveAsync(int employeeId)
    {
        await SetActiveAsync(employeeId, false);
        await api.ExecuteAsync(
            "UPDATE hr.employment SET status = 'TERMINATED', left_on = CURRENT_DATE - 1, leaving_reason = 'RESIGNED' WHERE employee_id = $1 AND left_on IS NULL",
            employeeId);
    }

    /// <summary>HR-6: a rehire adds a period.</summary>
    private Task StartPeriodAsync(int employeeId) =>
        api.ExecuteAsync("INSERT INTO hr.employment (employee_id, hired_on, status) VALUES ($1, CURRENT_DATE, 'ACTIVE')", employeeId);

    private Task SetStatusAsync(int employeeId, string status) =>
        api.ExecuteAsync("UPDATE hr.employment SET status = $2 WHERE employee_id = $1 AND left_on IS NULL", employeeId, status);
}
