using System.Net;
using System.Net.Http.Json;
using Erp.HR.Features;
using Erp.IntegrationTests.Infrastructure;
using Erp.Shared.Commands;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.HR;

public sealed class EmploymentSeparationTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const string Employments = "/api/hr/employments";
    private readonly HttpClient hr = api.LoginAs(ErpRoles.HR);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory, Trait("Rule", "HR-4"), Trait("Rule", "HR-5")]
    [InlineData(true, "RETIRED", "RETIRED")]
    [InlineData(false, "RESIGNED", "TERMINATED")]
    [InlineData(false, "TERMINATED", "TERMINATED")]
    [InlineData(false, "OTHER", "TERMINATED")]
    public async Task Same_day_departure_preserves_history_and_only_closes_the_existing_assignment(
        bool withAssignment, string reason, string status)
    {
        var options = await OptionsAsync();
        var employeeId = await api.CreateEmployeeAsync(hiredOn: options.Today);
        using var assigned = withAssignment ? await hr.PostWithKeyAsync("/api/hr/assignments",
            new AssignmentRequest(employeeId, options.Departments[0].Id, options.Positions[0].Id, null, options.Today)) : null;
        if (assigned is not null)
            Assert.Equal(HttpStatusCode.Created, assigned.StatusCode);
        var assignmentId = assigned is null ? (int?)null : (await assigned.ReadAsync<AssignmentSaved>()).AssignmentId;
        var initial = await HistoryAsync(employeeId);
        Assert.Null(initial.LeavingReason);
        var body = Request(initial, options.Today, reason);

        var key = Guid.NewGuid();
        using var response = await hr.PostWithKeyAsync(Route(employeeId), body, key);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = await response.ReadAsync<SeparationSaved>();
        Assert.Equal((employeeId, initial.EmploymentId, options.Today, status, reason, assignmentId),
            (saved.EmployeeId, saved.EmploymentId, saved.LeftOn, saved.Status, saved.Reason, saved.ClosedAssignmentId));
        using var replay = await hr.PostWithKeyAsync(Route(employeeId), body, key);
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues(IdempotencyKey.ReplayedHeaderName)));
        Assert.Equal(saved, await replay.ReadAsync<SeparationSaved>());
        using var stale = await hr.PostWithKeyAsync(Route(employeeId), body);
        await stale.AssertProblemAsync(HttpStatusCode.Conflict, "employment_status_stale");

        var history = await HistoryAsync(employeeId);
        Assert.Equal((initial.EmploymentId, initial.HiredOn, options.Today, status, 0),
            (history.EmploymentId, history.HiredOn, history.LeftOn, history.Status, history.StatusEventId));
        Assert.Equal(reason, history.LeavingReason);
        Assert.False(await api.QueryAsync<bool>("SELECT is_active FROM core.employee WHERE employee_id=$1", employeeId));
        Assert.Equal(reason, await api.QueryAsync<string>("SELECT leaving_reason FROM hr.employment WHERE employment_id=$1", initial.EmploymentId));
        Assert.Equal(withAssignment ? 1L : 0L, await api.QueryAsync<long>(
            "SELECT count(*) FROM hr.assignment WHERE employment_id=$1 AND ends_on=$2", initial.EmploymentId, options.Today));
        using var sameDayRehire = await hr.PostWithKeyAsync($"{Employments}/{employeeId}/rehire", new RehireRequest(options.Today));
        await sameDayRehire.AssertProblemAsync(HttpStatusCode.Conflict, "hr_employment_rehire_date");
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task History_keeps_a_leaving_reason_on_its_own_period_and_requires_the_HR_policy()
    {
        var today = (await OptionsAsync()).Today;
        var employeeId = await api.CreateEmployeeAsync(hiredOn: today.AddDays(-10));
        var prior = await HistoryAsync(employeeId);
        await api.ExecuteAsync(
            """
            WITH period AS (
                UPDATE hr.employment SET left_on = $2, status = 'TERMINATED', leaving_reason = 'RESIGNED'
                WHERE employment_id = $1 RETURNING employee_id
            )
            UPDATE core.employee SET is_active = FALSE
            WHERE employee_id IN (SELECT employee_id FROM period)
            """, prior.EmploymentId, today.AddDays(-1));

        using var rehire = await hr.PostWithKeyAsync($"{Employments}/{employeeId}/rehire", new RehireRequest(today));
        Assert.Equal(HttpStatusCode.Created, rehire.StatusCode);
        var current = await rehire.ReadAsync<EmploymentSaved>();
        var route = $"{Employments}/{employeeId}/history";
        using var read = await hr.GetAsync(route, Ct);
        Assert.Collection(await read.ReadAsync<EmploymentPeriod[]>(),
            open => Assert.Equal((current.EmploymentId, (string?)null), (open.EmploymentId, open.LeavingReason)),
            closed => Assert.Equal((prior.EmploymentId, (string?)"RESIGNED"), (closed.EmploymentId, closed.LeavingReason)));
        using var sales = api.LoginAs(ErpRoles.Sales);
        using var denied = await sales.GetAsync(route, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "HR-5")]
    public async Task Historical_or_future_date_bad_reason_and_stale_snapshot_change_nothing()
    {
        var today = (await OptionsAsync()).Today;
        var employeeId = await api.CreateEmployeeAsync(hiredOn: today.AddDays(-2));
        var initial = await HistoryAsync(employeeId);
        var permitted = Request(initial, today, "OTHER");
        foreach (var date in new[] { today.AddDays(-1), today.AddDays(1) })
        {
            using var response = await hr.PostWithKeyAsync(Route(employeeId), permitted with { LeftOn = date });
            await response.AssertProblemAsync(HttpStatusCode.Conflict, "hr_employment_separation_today");
        }
        using var invalid = await hr.PostWithKeyAsync(Route(employeeId), permitted with { Reason = "UNKNOWN" });
        await invalid.AssertProblemAsync(HttpStatusCode.Conflict, "hr_employment_separation_reason");
        using var stale = await hr.PostWithKeyAsync(Route(employeeId), permitted with { ExpectedStatusEventId = 10 });
        await stale.AssertProblemAsync(HttpStatusCode.Conflict, "employment_status_stale");
        Assert.Equal(initial, await HistoryAsync(employeeId));
        Assert.True(await api.QueryAsync<bool>("SELECT is_active FROM core.employee WHERE employee_id=$1", employeeId));
        using var sales = api.LoginAs(ErpRoles.Sales);
        using var refused = await sales.PostWithKeyAsync(Route(employeeId), permitted);
        await refused.AssertProblemAsync(HttpStatusCode.Forbidden, "forbidden");
        await api.AssertConsistentAsync();
    }

    [Fact, Trait("Rule", "CORE-9"), Trait("Rule", "HR-7")]
    public async Task Last_admin_and_unfinished_Production_order_block_departure_until_actual_handover()
    {
        var today = (await OptionsAsync()).Today;
        var admin = await api.QueryAsync<int>("SELECT employee_id FROM auth.user WHERE user_name='admin'");
        var blocker = await api.QueryAsync<string>("SELECT order_no FROM production.production_order WHERE status='IN_PROGRESS' ORDER BY production_order_id LIMIT 1");
        var assignee = await api.QueryAsync<int>("SELECT responsible_employee_id FROM production.production_order WHERE order_no=$1", blocker);
        var adminBefore = await HistoryAsync(admin);
        using var protectedAdmin = await hr.PostWithKeyAsync(Route(admin), Request(adminBefore, today, "RESIGNED"));
        await protectedAdmin.AssertProblemAsync(HttpStatusCode.Conflict, "last_admin");
        Assert.Equal(adminBefore, await HistoryAsync(admin));

        var assignedBefore = await HistoryAsync(assignee);
        using var blocked = await hr.PostWithKeyAsync(Route(assignee), Request(assignedBefore, today, "RESIGNED"));
        var problem = await blocked.AssertProblemAsync(HttpStatusCode.Conflict, "hr_employment_open_production");
        Assert.Contains(blocker, problem.GetProperty("title").GetString());
        Assert.Equal(assignedBefore, await HistoryAsync(assignee));
        Assert.True(await api.QueryAsync<bool>("SELECT is_active FROM core.employee WHERE employee_id=$1", assignee));

        var receiver = await api.CreateEmployeeAsync(hiredOn: today);
        using var productionAdmin = api.LoginAs(ErpRoles.Admin);
        var orderIds = await api.QueryAsync<int[]>("""
            SELECT array_agg(production_order_id ORDER BY production_order_id) FROM production.production_order
            WHERE responsible_employee_id=$1 AND status IN ('PLANNED','RELEASED','IN_PROGRESS')
            """, assignee);
        Assert.NotEmpty(orderIds);
        foreach (var id in orderIds)
        {
            using var handed = await productionAdmin.PutAsJsonAsync(
                $"/api/production-orders/{id}/responsible", new { EmployeeId = receiver }, Ct);
            Assert.Equal(HttpStatusCode.OK, handed.StatusCode);
        }
        using var permitted = await hr.PostWithKeyAsync(Route(assignee), Request(assignedBefore, today, "RESIGNED"));
        Assert.Equal(HttpStatusCode.OK, permitted.StatusCode);
        using var returned = await productionAdmin.PutAsJsonAsync(
            $"/api/production-orders/{orderIds[0]}/responsible", new { EmployeeId = assignee }, Ct);
        await returned.AssertProblemAsync(HttpStatusCode.Conflict, "responsible_not_active");
        Assert.Equal(receiver, await api.QueryAsync<int>(
            "SELECT responsible_employee_id FROM production.production_order WHERE production_order_id=$1", orderIds[0]));
        await api.AssertConsistentAsync();
    }

    private async Task<AssignmentOptions> OptionsAsync() =>
        await (await hr.GetAsync("/api/hr/assignments/options", Ct)).ReadAsync<AssignmentOptions>();
    private async Task<EmploymentPeriod> HistoryAsync(int id) =>
        Assert.Single(await (await hr.GetAsync($"{Employments}/{id}/history", Ct)).ReadAsync<EmploymentPeriod[]>());
    private static string Route(int id) => $"{Employments}/{id}/separation";
    private static SeparationRequest Request(EmploymentPeriod expected, DateOnly today, string reason) =>
        new(today, reason, expected.EmploymentId, expected.Status, expected.StatusEventId);
}
