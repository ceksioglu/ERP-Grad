using System.Net;
using System.Net.Http.Json;
using Erp.Core.Features.Users;
using Erp.IntegrationTests.Infrastructure;
using Erp.Shared.Users;
using Npgsql;

namespace Erp.IntegrationTests.Core;

/// <summary>
/// CORE-9: account changes always leave an Admin who can sign in. The tests lock other Admins behind the API's back,
/// so that two new ones are the only usable Admins; that's safe because each test class has its own database.
/// "leave" stands for HR making an employee inactive, which calls IAdminAccounts first (POST /test/employees/{id}/leave).
/// </summary>
public sealed class LastAdminTests(ErpApi api) : IClassFixture<ErpApi>
{
    private sealed record Admin(UserDetails User, HttpClient Client);

    private readonly HttpClient hr = api.LoginAs(ErpRoles.HR);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public static TheoryData<string, string> TakingEachOtherAway() => new()
    {
        { "lock", "lock" },
        { "demote", "demote" },
        { "lock", "demote" },
        { "leave", "leave" }, // HR makes both leave
    };

    [Theory]
    [MemberData(nameof(TakingEachOtherAway))]
    [Trait("Rule", "CORE-9")]
    public async Task Two_last_Admins_taking_each_other_away_at_once_leave_one(string first, string second)
    {
        var a = await NewAdminAsync();
        var b = await NewAdminAsync();
        var inactive = await NewAdminAsync(); // has the Admin role, but can't sign in, so doesn't count
        await api.ExecuteAsync("UPDATE core.employee SET is_active = false WHERE employee_id = $1", inactive.User.EmployeeId);
        await LockAdminsExceptAsync(a, b, inactive);

        var responses = await AtOnceAsync(() => TakeAwayAsync(a, first, b), () => TakeAwayAsync(b, second, a));

        Assert.Single(responses, response => response.IsSuccessStatusCode);
        await responses.Single(response => !response.IsSuccessStatusCode).AssertProblemAsync(HttpStatusCode.Conflict, "last_admin");
        Assert.Equal(1, await UsableAdminsAsync(a, b));
    }

    [Fact]
    [Trait("Rule", "CORE-9")]
    public async Task An_Admin_locking_another_while_HR_makes_them_leave_leaves_one()
    {
        var a = await NewAdminAsync();
        var b = await NewAdminAsync();
        await LockAdminsExceptAsync(a, b);

        var responses = await AtOnceAsync(() => TakeAwayAsync(a, "lock", b), () => TakeAwayAsync(b, "leave", a));

        // Either the lock goes first and HR is refused, or HR goes first and a can no longer act.
        var refused = Assert.Single(responses, response => !response.IsSuccessStatusCode);
        if (refused.StatusCode == HttpStatusCode.Conflict)
        {
            await refused.AssertProblemAsync(HttpStatusCode.Conflict, "last_admin");
        }
        else
        {
            await refused.AssertProblemAsync(HttpStatusCode.Forbidden, "employee_not_active");
        }
        Assert.Equal(1, await UsableAdminsAsync(a, b));
    }

    [Fact]
    [Trait("Rule", "CORE-9")]
    public async Task HR_can_make_an_Admin_leave_unless_they_are_the_last()
    {
        var a = await NewAdminAsync();
        var b = await NewAdminAsync();
        await LockAdminsExceptAsync(a, b);

        var first = await TakeAwayAsync(a, "leave", b);
        var last = await TakeAwayAsync(b, "leave", a);

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        await last.AssertProblemAsync(HttpStatusCode.Conflict, "last_admin");
        Assert.True(await api.QueryAsync<bool>("SELECT is_active FROM core.employee WHERE employee_id = $1", a.User.EmployeeId));
        Assert.Equal(1, await UsableAdminsAsync(a, b));
    }

    [Fact]
    [Trait("Rule", "CORE-9")]
    public async Task An_Admin_locked_out_by_wrong_passwords_still_counts()
    {
        var a = await NewAdminAsync();
        var b = await NewAdminAsync();
        var lockedOut = await NewAdminAsync();
        await LockAdminsExceptAsync(a, b, lockedOut);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await api.Anonymous().PostAsJsonAsync("/api/auth/login", new { userName = lockedOut.User.UserName, password = "Wrong-password-1" }, Cancel);
        }
        Assert.True((await a.Client.GetFromJsonAsync<UserDetails>($"/api/users/{lockedOut.User.UserId}", Cancel))!.Locked);

        var responses = await AtOnceAsync(() => TakeAwayAsync(a, "lock", b), () => TakeAwayAsync(b, "lock", a));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        Assert.Equal(1, await UsableAdminsAsync(a, b, lockedOut)); // it can sign in again in a few minutes
    }

    [Fact]
    [Trait("Rule", "CORE-9")]
    public async Task An_Admin_can_lock_or_demote_another_while_one_remains()
    {
        var a = await NewAdminAsync();
        var b = await NewAdminAsync();
        await LockAdminsExceptAsync(a, b);

        var locked = await TakeAwayAsync(a, "lock", b);
        (await a.Client.PostAsync($"/api/users/{b.User.UserId}/unlock", null, Cancel)).EnsureSuccessStatusCode();
        var demoted = await TakeAwayAsync(a, "demote", b);

        Assert.True((await locked.ReadAsync<UserDetails>()).Locked);
        Assert.Equal([ErpRoles.Sales], (await demoted.ReadAsync<UserDetails>()).Roles);
        Assert.Equal(1, await UsableAdminsAsync(a, b));
    }

    /// <summary>A new Admin, already signed in. The development admin creates it, so it's unlocked first.</summary>
    private async Task<Admin> NewAdminAsync()
    {
        await api.ExecuteAsync("UPDATE auth.user SET lockout_end = NULL WHERE user_name = 'admin'");
        var (user, client) = await api.CreateUserAsync(ErpRoles.Admin);
        (await client.GetAsync("/api/auth/me", Cancel)).EnsureSuccessStatusCode();
        return new Admin(user, client);
    }

    /// <summary>Locks every other account with the Admin role, as an Admin would, but without ending its tokens.</summary>
    private Task LockAdminsExceptAsync(params Admin[] keep) => api.ExecuteAsync(
        """
        UPDATE auth.user SET lockout_end = '9999-12-31 00:00:00+00'
        WHERE id IN (SELECT ur.user_id FROM auth.user_role ur JOIN auth.role r ON r.id = ur.role_id WHERE r.name = 'Admin')
          AND id <> ALL($1)
        """,
        keep.Select(admin => admin.User.UserId).ToArray());

    /// <summary>How many of these accounts still have the Admin role, aren't locked by an Admin and have an active employee.</summary>
    private Task<long> UsableAdminsAsync(params Admin[] admins) => api.QueryAsync<long>(
        """
        SELECT count(*) FROM auth.user u
        JOIN auth.user_role ur ON ur.user_id = u.id
        JOIN auth.role r ON r.id = ur.role_id AND r.name = 'Admin'
        JOIN core.employee e ON e.employee_id = u.employee_id AND e.is_active
        WHERE u.id = ANY($1) AND (u.lockout_end IS NULL OR u.lockout_end < '9999-12-31 00:00:00+00')
        """,
        admins.Select(admin => admin.User.UserId).ToArray());

    /// <summary>Takes an Admin away: <paramref name="by"/> locks or demotes them, or HR makes their employee leave.</summary>
    private Task<HttpResponseMessage> TakeAwayAsync(Admin by, string how, Admin from) => how switch
    {
        "lock" => by.Client.PostAsync($"/api/users/{from.User.UserId}/lock", null, Cancel),
        "demote" => by.Client.PutAsJsonAsync($"/api/users/{from.User.UserId}/roles", new RolesRequest([ErpRoles.Sales]), Cancel),
        "leave" => hr.PostAsync($"/test/employees/{from.User.EmployeeId}/leave", null, Cancel),
        _ => throw new ArgumentOutOfRangeException(nameof(how), how, null),
    };

    /// <summary>
    /// Makes requests that would otherwise race really run at the same moment: the test holds the Admin role's lock
    /// while they start, so both get past sign-in and wait inside their commands, then lets them go.
    /// </summary>
    private async Task<HttpResponseMessage[]> AtOnceAsync(params Func<Task<HttpResponseMessage>>[] sends)
    {
        await using var connection = new NpgsqlConnection(api.ConnectionString);
        await connection.OpenAsync(Cancel);
        await using var hold = await connection.BeginTransactionAsync(Cancel);
        await using (var lockRole = new NpgsqlCommand("SELECT 1 FROM auth.role WHERE name = 'Admin' FOR UPDATE", connection, hold))
        {
            await lockRole.ExecuteNonQueryAsync(Cancel);
        }

        var requests = sends.Select(send => send()).ToList();
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (await api.QueryAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'") < requests.Count)
        {
            if (DateTime.UtcNow > deadline || requests.Any(request => request.IsCompleted))
            {
                Assert.Fail("Not every request waited for the Admin role's lock: " +
                            string.Join(", ", requests.Where(request => request.IsCompleted).Select(request => (int)request.Result.StatusCode)));
            }
            await Task.Delay(20, Cancel);
        }
        await hold.CommitAsync(Cancel);
        return await Task.WhenAll(requests);
    }
}
