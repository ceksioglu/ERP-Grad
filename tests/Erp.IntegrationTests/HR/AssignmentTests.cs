using System.Net;
using Erp.HR.Features;
using Erp.IntegrationTests.Infrastructure;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.HR;

public sealed class AssignmentTests(ErpApi api) : IClassFixture<ErpApi>
{
    private readonly HttpClient hr = api.LoginAs(ErpRoles.HR);
    private const string Path = "/api/hr/assignments";

    private async Task<AssignmentOptions> OptionsAsync(DateOnly? day = null)
    {
        var suffix = day is DateOnly date ? FormattableString.Invariant($"?startsOn={date:yyyy-MM-dd}") : "";
        return await (await hr.GetAsync(Path + "/options" + suffix, TestContext.Current.CancellationToken))
            .ReadAsync<AssignmentOptions>();
    }

    private async Task<AssignmentRequest> RequestAsync()
    {
        var options = await OptionsAsync();
        // The integration class shares one DB, so each test owns its employee and prior assignment.
        var department = options.Departments.First().Id;
        var position = options.Positions.First().Id;
        var hireDay = options.Today.AddDays(-30);
        var employeeId = await api.QueryAsync<int>(
            """
            WITH person AS (
                INSERT INTO core.employee (employee_no, first_name, last_name)
                VALUES ($1, 'Integration', 'Fixture') RETURNING employee_id
            ), employment AS (
                INSERT INTO hr.employment (employee_id, hired_on)
                SELECT employee_id, $2 FROM person RETURNING employment_id
            ), previous AS (
                INSERT INTO hr.assignment (employment_id, department_id, position_id, starts_on)
                SELECT employment_id, $3, $4, $2 FROM employment RETURNING assignment_id
            )
            SELECT employee_id FROM person CROSS JOIN previous
            """,
            $"HR-{Guid.NewGuid():N}"[..10], hireDay, department, position);
        return new AssignmentRequest(employeeId, options.Departments.Last().Id, options.Positions.Last().Id, null, options.Today);
    }

    private async Task<IReadOnlyList<AssignmentHistoryRow>> HistoryAsync(int employeeId) =>
        await (await hr.GetAsync(Path + "/history/" + employeeId, TestContext.Current.CancellationToken))
            .ReadAsync<List<AssignmentHistoryRow>>();

    [Fact]
    [Trait("Rule", "HR-3")]
    public async Task Transfer_closes_previous_day_and_history_reports_both_periods()
    {
        var request = await RequestAsync();
        var before = await HistoryAsync(request.EmployeeId);
        var old = Assert.Single(before, row => row.EndsOn is null);
        var key = Guid.NewGuid();

        var response = await hr.PostWithKeyAsync(Path, request, key);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var saved = await response.ReadAsync<AssignmentSaved>();
        var replay = await (await hr.PostWithKeyAsync(Path, request, key)).ReadAsync<AssignmentSaved>();
        Assert.Equal(saved, replay);

        var rows = await HistoryAsync(request.EmployeeId);
        var current = Assert.Single(rows, row => row.EndsOn is null);
        Assert.Equal((saved.AssignmentId, request.StartsOn!.Value), (current.AssignmentId, current.StartsOn));
        Assert.Equal(request.StartsOn!.Value.AddDays(-1), rows.Single(row => row.AssignmentId == old.AssignmentId).EndsOn);
        Assert.Equal(before.Count + 1, rows.Count);
        await (await hr.PostWithKeyAsync(Path, request)).AssertProblemAsync(HttpStatusCode.Conflict, "hr_assignment_date_order");
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "HR-2")]
    public async Task Rejects_future_dates_and_inactive_departments_without_changing_history()
    {
        var request = await RequestAsync();
        var before = await HistoryAsync(request.EmployeeId);
        await (await hr.PostWithKeyAsync(Path, request with { StartsOn = request.StartsOn!.Value.AddDays(1) }))
            .AssertProblemAsync(HttpStatusCode.Conflict, "hr_assignment_employee_date");
        var inactiveDepartment = await api.QueryAsync<int>(
            """
            INSERT INTO core.department (department_code, department_name, is_active)
            VALUES ($1, $2, FALSE) RETURNING department_id
            """,
            $"HR-{Guid.NewGuid():N}"[..10], $"HR inactive test {Guid.NewGuid():N}");
        await (await hr.PostWithKeyAsync(Path, request with { DepartmentId = inactiveDepartment }))
            .AssertProblemAsync(HttpStatusCode.Conflict, "hr_assignment_inactive_selection");
        Assert.Equal(before.ToArray(), (await HistoryAsync(request.EmployeeId)).ToArray());
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "HR-10")]
    public async Task Rejects_current_assignment_as_its_own_supervisor()
    {
        var request = await RequestAsync();
        var old = Assert.Single(await HistoryAsync(request.EmployeeId), row => row.EndsOn is null);
        var response = await hr.PostWithKeyAsync(Path, request with { SupervisorAssignmentId = old.AssignmentId });
        await response.AssertProblemAsync(HttpStatusCode.Conflict, "hr_assignment_supervisor_cycle");
        Assert.Single(await HistoryAsync(request.EmployeeId), row => row.EndsOn is null);
    }

    [Fact]
    [Trait("Rule", "HR-10")]
    public async Task Accepts_a_supervisor_covering_the_start_date_and_reports_the_labels()
    {
        var manager = await RequestAsync();
        var report = await RequestAsync();
        var options = await OptionsAsync(report.StartsOn!.Value);
        var supervisor = Assert.Single(options.Supervisors, option => option.EmployeeId == manager.EmployeeId);
        var response = await hr.PostWithKeyAsync(Path, report with { SupervisorAssignmentId = supervisor.Id });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var history = Assert.Single(await HistoryAsync(report.EmployeeId), row => row.EndsOn is null);
        Assert.Equal(supervisor.Label, history.Supervisor);
        Assert.Equal(options.Departments.Single(x => x.Id == report.DepartmentId).Label, history.Department);
        Assert.Equal(options.Positions.Single(x => x.Id == report.PositionId).Label, history.Position);
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "HR-10")]
    public async Task Past_options_include_former_supervisor_only_in_their_recorded_period()
    {
        var manager = await RequestAsync();
        var report = await RequestAsync();
        var managerExit = manager.StartsOn!.Value.AddDays(-5);
        var managerRow = Assert.Single(await HistoryAsync(manager.EmployeeId));
        await api.QueryAsync<int>(
            """
            WITH closed_assignment AS (
                UPDATE hr.assignment SET ends_on = $1 WHERE assignment_id = $2 RETURNING employment_id
            ), closed_employment AS (
                UPDATE hr.employment SET status = 'TERMINATED', left_on = $1, leaving_reason = 'RESIGNED'
                WHERE employment_id IN (SELECT employment_id FROM closed_assignment) RETURNING employee_id
            )
            UPDATE core.employee SET is_active = FALSE
            WHERE employee_id IN (SELECT employee_id FROM closed_employment) RETURNING employee_id
            """, managerExit, managerRow.AssignmentId);
        var today = await OptionsAsync();
        Assert.DoesNotContain(today.Employees, option => option.Id == manager.EmployeeId);
        Assert.Contains(today.HistoryEmployees, option => option.Id == manager.EmployeeId);
        Assert.DoesNotContain(today.Supervisors, option => option.Id == managerRow.AssignmentId);

        var backdated = await OptionsAsync(managerExit);
        var supervisor = Assert.Single(backdated.Supervisors, option => option.Id == managerRow.AssignmentId);
        Assert.Equal(manager.EmployeeId, supervisor.EmployeeId);
        var response = await hr.PostWithKeyAsync(Path, report with
        { StartsOn = managerExit, SupervisorAssignmentId = managerRow.AssignmentId });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(supervisor.Label, Assert.Single(await HistoryAsync(report.EmployeeId), x => x.EndsOn is null).Supervisor);
        await (await hr.PostWithKeyAsync(Path, report with { SupervisorAssignmentId = managerRow.AssignmentId }))
            .AssertProblemAsync(HttpStatusCode.Conflict, "hr_assignment_supervisor_date");
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "HR-10")]
    public async Task Rejects_an_indirect_chain_back_to_the_same_employee()
    {
        var a = await RequestAsync();
        var b = await RequestAsync();
        var openA = Assert.Single(await HistoryAsync(a.EmployeeId));
        var date = b.StartsOn!.Value.AddDays(-5);
        var saveB = await hr.PostWithKeyAsync(Path, b with { StartsOn = date, SupervisorAssignmentId = openA.AssignmentId });
        Assert.Equal(HttpStatusCode.Created, saveB.StatusCode);
        var savedB = await saveB.ReadAsync<AssignmentSaved>();
        await (await hr.PostWithKeyAsync(Path, a with { SupervisorAssignmentId = savedB.AssignmentId }))
            .AssertProblemAsync(HttpStatusCode.Conflict, "hr_assignment_supervisor_cycle");
        Assert.Equal(openA, Assert.Single(await HistoryAsync(a.EmployeeId)));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "HR-10")]
    public async Task Manager_transfer_cannot_break_a_report_start_but_can_follow_it()
    {
        var manager = await RequestAsync();
        var report = await RequestAsync();
        var oldManagerRow = Assert.Single(await HistoryAsync(manager.EmployeeId));
        var reportStart = report.StartsOn!.Value.AddDays(-4);
        var savedReport = await hr.PostWithKeyAsync(Path,
            report with { StartsOn = reportStart, SupervisorAssignmentId = oldManagerRow.AssignmentId });
        Assert.Equal(HttpStatusCode.Created, savedReport.StatusCode);
        await (await hr.PostWithKeyAsync(Path, manager with { StartsOn = reportStart }))
            .AssertProblemAsync(HttpStatusCode.Conflict, "hr_assignment_supervisor_period_in_use");
        Assert.Equal(oldManagerRow, Assert.Single(await HistoryAsync(manager.EmployeeId)));

        var validTransfer = await hr.PostWithKeyAsync(Path, manager with { StartsOn = reportStart.AddDays(1) });
        Assert.Equal(HttpStatusCode.Created, validTransfer.StatusCode);
        Assert.Equal(reportStart, (await HistoryAsync(manager.EmployeeId)).Single(row => row.AssignmentId == oldManagerRow.AssignmentId).EndsOn);
        Assert.NotNull(Assert.Single(await HistoryAsync(report.EmployeeId), row => row.EndsOn is null).Supervisor);
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Sales_cannot_access_assignment_options_report_or_write()
    {
        using var sales = api.LoginAs(ErpRoles.Sales);
        var request = await RequestAsync();
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.GetAsync(Path + "/options", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.GetAsync(Path + "/history/" + request.EmployeeId, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.PostWithKeyAsync(Path, request)).StatusCode);
    }

    [Fact]
    public async Task Concurrent_transfers_for_same_start_leave_exactly_one_new_row()
    {
        var request = await RequestAsync();
        var before = await HistoryAsync(request.EmployeeId);
        var results = await Http.ParallelAsync(20, _ => hr.PostWithKeyAsync(Path, request));
        Assert.Single(results, result => result.StatusCode == HttpStatusCode.Created);
        Assert.Equal(19, results.Count(result => result.StatusCode == HttpStatusCode.Conflict));
        var rows = await HistoryAsync(request.EmployeeId);
        Assert.Equal(before.Count + 1, rows.Count);
        Assert.Single(rows, row => row.EndsOn is null);
        await api.AssertConsistentAsync();
    }
}
