using System.Net;
using System.Net.Http.Json;
using Erp.HR.Features;
using Erp.IntegrationTests.Infrastructure;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.HR;

public sealed class EmploymentStatusTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const string EmploymentPath = "/api/hr/employments";
    private const string AssignmentPath = "/api/hr/assignments";
    private readonly HttpClient hr = api.LoginAs(ErpRoles.HR);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string StatusPath(int employeeId) => $"{EmploymentPath}/{employeeId}/status";

    private Task<HttpResponseMessage> ChangeAsync(int employeeId, string status, EmploymentPeriod expected, Guid? key = null) =>
        hr.PostWithKeyAsync(StatusPath(employeeId), new EmploymentStatusRequest(status, expected.EmploymentId, expected.Status, expected.StatusEventId), key);

    private async Task<AssignmentOptions> OptionsAsync() =>
        await (await hr.GetAsync(AssignmentPath + "/options", Ct)).ReadAsync<AssignmentOptions>();

    private async Task<EmploymentPeriod> PeriodAsync(int employeeId) =>
        Assert.Single(await (await hr.GetAsync($"{EmploymentPath}/{employeeId}/history", Ct)).ReadAsync<EmploymentPeriod[]>());

    private async Task<AssignmentHistoryRow[]> AssignmentsAsync(int employeeId) =>
        await (await hr.GetAsync($"{AssignmentPath}/history/{employeeId}", Ct)).ReadAsync<AssignmentHistoryRow[]>();

    private Task<bool> IsActiveAsync(int employeeId) =>
        api.QueryAsync<bool>("SELECT is_active FROM core.employee WHERE employee_id = $1", employeeId);

    [Theory]
    [InlineData("ON_LEAVE", "On leave")]
    [InlineData("SUSPENDED", "Suspended")]
    [Trait("Rule", "HR-9")]
    public async Task Temporary_status_preserves_assignment_and_blocks_login_and_writes_until_return(string temporary, string label)
    {
        var options = await OptionsAsync();
        var employeeId = await api.CreateEmployeeAsync(hiredOn: options.Today.AddDays(-12));
        var (user, target) = await api.CreateUserAsync(employeeId, ErpRoles.HR);
        using var targetClient = target;
        using var anonymous = api.Anonymous();
        (await targetClient.GetAsync("/api/auth/me", Ct)).EnsureSuccessStatusCode();
        var request = new AssignmentRequest(employeeId, options.Departments[0].Id, options.Positions[0].Id,
            null, options.Today.AddDays(-7));
        (await hr.PostWithKeyAsync(AssignmentPath, request)).EnsureSuccessStatusCode();
        var initial = await PeriodAsync(employeeId);
        var assignments = await AssignmentsAsync(employeeId);
        Assert.Single(assignments);

        var pauseKey = Guid.NewGuid();
        var paused = await ChangeAsync(employeeId, temporary, initial, pauseKey);
        Assert.Equal(HttpStatusCode.OK, paused.StatusCode);
        var pausedPeriod = await paused.ReadAsync<EmploymentPeriod>();
        Assert.Equal(initial with { Status = temporary, StatusLabel = label, StatusEventId = pausedPeriod.StatusEventId }, pausedPeriod);
        Assert.Equal(pausedPeriod, await (await ChangeAsync(employeeId, temporary, initial, pauseKey)).ReadAsync<EmploymentPeriod>());
        await (await ChangeAsync(employeeId, temporary, pausedPeriod)).AssertProblemAsync(HttpStatusCode.Conflict, "hr_employment_invalid_transition");
        Assert.False(await IsActiveAsync(employeeId));
        Assert.Equal(pausedPeriod, await PeriodAsync(employeeId));
        Assert.Equal(assignments, await AssignmentsAsync(employeeId));
        await (await anonymous.PostAsJsonAsync("/api/auth/login", new { userName = user.UserName, password = ErpApi.Password }, Ct))
            .AssertProblemAsync(HttpStatusCode.Forbidden, "employee_not_active");
        // The session from before has ended, so its writes are refused before the employee's status is even checked.
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await targetClient.PostWithKeyAsync(AssignmentPath, request with { StartsOn = options.Today })).StatusCode);

        var resumeKey = Guid.NewGuid();
        var returned = await ChangeAsync(employeeId, "ACTIVE", pausedPeriod, resumeKey);
        Assert.Equal(HttpStatusCode.OK, returned.StatusCode);
        var returnedPeriod = await returned.ReadAsync<EmploymentPeriod>();
        Assert.True(returnedPeriod.StatusEventId > pausedPeriod.StatusEventId);
        Assert.Equal(initial with { StatusEventId = returnedPeriod.StatusEventId }, returnedPeriod);
        Assert.Equal(returnedPeriod, await (await ChangeAsync(employeeId, "ACTIVE", pausedPeriod, resumeKey)).ReadAsync<EmploymentPeriod>());
        Assert.True(await IsActiveAsync(employeeId));
        Assert.Equal(returnedPeriod, await PeriodAsync(employeeId));
        Assert.Equal(assignments, await AssignmentsAsync(employeeId));
        Assert.True(await api.QueryAsync<bool>("SELECT leaving_reason IS NULL FROM hr.employment WHERE employment_id = $1", initial.EmploymentId));

        // Verify both a new sign-in and a real persisted write are possible again.
        using var fresh = api.SignedIn(user.UserName, ErpApi.Password);
        Assert.Equal(HttpStatusCode.Created,
            (await fresh.PostWithKeyAsync(AssignmentPath, request with { StartsOn = options.Today })).StatusCode);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "CORE-9")]
    public async Task The_last_usable_admin_cannot_be_placed_on_leave_or_suspended()
    {
        var employeeId = await api.QueryAsync<int>("SELECT employee_id FROM auth.user WHERE user_name = 'admin'");
        var initial = await PeriodAsync(employeeId);
        var assignments = await AssignmentsAsync(employeeId);
        foreach (var state in new[] { "ON_LEAVE", "SUSPENDED" })
            await (await ChangeAsync(employeeId, state, initial)).AssertProblemAsync(HttpStatusCode.Conflict, "last_admin");

        Assert.True(await IsActiveAsync(employeeId));
        Assert.Equal(initial, await PeriodAsync(employeeId));
        Assert.Equal(assignments, await AssignmentsAsync(employeeId));
        using var admin = api.LoginAs(ErpRoles.Admin);
        (await admin.GetAsync("/api/auth/me", Ct)).EnsureSuccessStatusCode();
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Rejects_invalid_and_closed_transitions_without_changing_state()
    {
        var today = (await OptionsAsync()).Today;
        var active = await api.CreateEmployeeAsync(hiredOn: today.AddDays(-10));
        var onLeave = await api.CreateEmployeeAsync(isActive: false, employmentStatus: "ON_LEAVE", hiredOn: today.AddDays(-10));
        var closed = await api.CreateEmployeeAsync(hiredOn: today.AddDays(-10));
        await api.ExecuteAsync(
            """
            WITH ended AS (
                UPDATE hr.employment SET left_on = $2, status = 'TERMINATED', leaving_reason = 'RESIGNED'
                WHERE employee_id = $1 RETURNING employee_id
            )
            UPDATE core.employee SET is_active = FALSE WHERE employee_id IN (SELECT employee_id FROM ended)
            """, closed, today.AddDays(-4));
        var cases = new[] { (active, "TERMINATED"), (active, "ACTIVE"), (onLeave, "SUSPENDED"), (closed, "ACTIVE"), (closed, "ON_LEAVE") };
        foreach (var (employeeId, status) in cases)
        {
            var before = await PeriodAsync(employeeId);
            var activeBefore = await IsActiveAsync(employeeId);
            await (await ChangeAsync(employeeId, status, before)).AssertProblemAsync(HttpStatusCode.Conflict,
                employeeId == closed ? "employment_status_stale" : "hr_employment_invalid_transition");
            Assert.Equal(before, await PeriodAsync(employeeId));
            Assert.Equal(activeBefore, await IsActiveAsync(employeeId));
        }
        await (await ChangeAsync(int.MaxValue, "ON_LEAVE", await PeriodAsync(active))).AssertProblemAsync(HttpStatusCode.NotFound, "hr_employee_not_found");
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Twenty_parallel_pauses_allow_only_one_transition()
    {
        var employeeId = await api.CreateEmployeeAsync();
        var initial = await PeriodAsync(employeeId);
        var responses = await Http.ParallelAsync(20, i => ChangeAsync(employeeId, i % 2 == 0 ? "ON_LEAVE" : "SUSPENDED", initial));
        var winner = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
        foreach (var response in responses.Where(r => r != winner))
            await response.AssertProblemAsync(HttpStatusCode.Conflict, "employment_status_stale");

        var period = await winner.ReadAsync<EmploymentPeriod>();
        Assert.Contains(period.Status, new[] { "ON_LEAVE", "SUSPENDED" });
        Assert.Equal(initial.EmploymentId, period.EmploymentId);
        Assert.Equal(period, await PeriodAsync(employeeId));
        Assert.False(await IsActiveAsync(employeeId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task A_stale_request_does_not_pause_a_new_employment_period()
    {
        var today = (await OptionsAsync()).Today;
        var employeeId = await api.CreateEmployeeAsync(hiredOn: today.AddDays(-20));
        var previous = await PeriodAsync(employeeId);
        await api.ExecuteAsync(
            """
            WITH ended AS (
                UPDATE hr.employment SET left_on = $2, status = 'TERMINATED', leaving_reason = 'RESIGNED'
                WHERE employment_id = $1 RETURNING employee_id
            )
            UPDATE core.employee SET is_active = FALSE WHERE employee_id IN (SELECT employee_id FROM ended)
            """, previous.EmploymentId, today.AddDays(-5));
        await (await hr.PostWithKeyAsync($"{EmploymentPath}/{employeeId}/rehire", new RehireRequest(today.AddDays(-4))))
            .ReadAsync<EmploymentSaved>();
        var url = $"{EmploymentPath}/{employeeId}/history";
        var before = await (await hr.GetAsync(url, Ct)).ReadAsync<EmploymentPeriod[]>();
        var current = Assert.Single(before, p => p.LeftOn is null);
        Assert.NotEqual(previous.EmploymentId, current.EmploymentId);
        Assert.Equal("ACTIVE", current.Status);
        await (await ChangeAsync(employeeId, "ON_LEAVE", previous))
            .AssertProblemAsync(HttpStatusCode.Conflict, "employment_status_stale");
        Assert.True(await IsActiveAsync(employeeId));
        Assert.Equal(before, await (await hr.GetAsync(url, Ct)).ReadAsync<EmploymentPeriod[]>());
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task A_same_period_stale_status_does_not_resume_a_later_suspension()
    {
        var employeeId = await api.CreateEmployeeAsync();
        var active = await PeriodAsync(employeeId);
        var leave = await (await ChangeAsync(employeeId, "ON_LEAVE", active)).ReadAsync<EmploymentPeriod>();
        var resumed = await (await ChangeAsync(employeeId, "ACTIVE", leave)).ReadAsync<EmploymentPeriod>();
        var suspended = await (await ChangeAsync(employeeId, "SUSPENDED", resumed)).ReadAsync<EmploymentPeriod>();
        Assert.Equal(leave.EmploymentId, suspended.EmploymentId);
        await (await ChangeAsync(employeeId, "ACTIVE", leave))
            .AssertProblemAsync(HttpStatusCode.Conflict, "employment_status_stale");
        Assert.False(await IsActiveAsync(employeeId));
        Assert.Equal(suspended, await PeriodAsync(employeeId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Old_return_cannot_end_a_second_leave_in_the_same_period()
    {
        var employeeId = await api.CreateEmployeeAsync();
        var active = await PeriodAsync(employeeId);
        Assert.Equal(0, active.StatusEventId);
        var firstLeave = await (await ChangeAsync(employeeId, "ON_LEAVE", active)).ReadAsync<EmploymentPeriod>();
        using var other = api.LoginAs(ErpRoles.HR);
        var oldView = Assert.Single(await (await other.GetAsync($"{EmploymentPath}/{employeeId}/history", Ct))
            .ReadAsync<EmploymentPeriod[]>());
        Assert.Equal(firstLeave, oldView);
        var returned = await (await ChangeAsync(employeeId, "ACTIVE", firstLeave)).ReadAsync<EmploymentPeriod>();
        var secondLeave = await (await ChangeAsync(employeeId, "ON_LEAVE", returned)).ReadAsync<EmploymentPeriod>();
        Assert.Equal(firstLeave with { StatusEventId = secondLeave.StatusEventId }, secondLeave);
        Assert.True(secondLeave.StatusEventId > firstLeave.StatusEventId);

        await (await other.PostWithKeyAsync(StatusPath(employeeId),
            new EmploymentStatusRequest("ACTIVE", oldView.EmploymentId, oldView.Status, oldView.StatusEventId)))
            .AssertProblemAsync(HttpStatusCode.Conflict, "employment_status_stale");
        Assert.False(await IsActiveAsync(employeeId));
        Assert.Equal(secondLeave, await PeriodAsync(employeeId));
        Assert.Equal(3L, await EventCountAsync(secondLeave.EmploymentId));

        var key = Guid.NewGuid();
        var freshReturn = await (await ChangeAsync(employeeId, "ACTIVE", secondLeave, key)).ReadAsync<EmploymentPeriod>();
        Assert.True(await IsActiveAsync(employeeId));
        Assert.Equal(freshReturn, await PeriodAsync(employeeId));
        var replay = await ChangeAsync(employeeId, "ACTIVE", secondLeave, key);
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotent-Replayed")));
        Assert.Equal(freshReturn, await replay.ReadAsync<EmploymentPeriod>());
        Assert.Equal(4L, await EventCountAsync(secondLeave.EmploymentId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Missing_revision_is_not_treated_as_an_event_free_snapshot()
    {
        var employeeId = await api.CreateEmployeeAsync();
        var active = await PeriodAsync(employeeId);
        var missing = await hr.PostWithKeyAsync(StatusPath(employeeId), new
        { status = "ON_LEAVE", expectedEmploymentId = active.EmploymentId, expectedStatus = active.Status });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(active, await PeriodAsync(employeeId));
        Assert.True(await IsActiveAsync(employeeId));
        Assert.Equal(0L, await EventCountAsync(active.EmploymentId));
    }

    private Task<long> EventCountAsync(int employmentId) => api.QueryAsync<long>(
        "SELECT count(*) FROM hr.employment_status_event WHERE employment_id = $1", employmentId);

    [Fact]
    public async Task Sales_cannot_change_employment_status()
    {
        using var sales = api.LoginAs(ErpRoles.Sales);
        var response = await sales.PostWithKeyAsync(StatusPath(1), new EmploymentStatusRequest("ON_LEAVE", 1, "ACTIVE", 0));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
