using System.Net;
using Erp.HR.Features;
using Erp.IntegrationTests.Infrastructure;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.HR;

public sealed class AssignmentTests(ErpApi api) : IClassFixture<ErpApi>
{
    private readonly HttpClient hr = api.LoginAs(ErpRoles.HR);
    private const string Path = "/api/hr/assignments";

    private async Task<AssignmentRequest> RequestAsync()
    {
        var options = await (await hr.GetAsync(Path + "/options", TestContext.Current.CancellationToken))
            .ReadAsync<AssignmentOptions>();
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
        await api.QueryAsync<int>("UPDATE core.department SET is_active = FALSE WHERE department_id = $1 RETURNING department_id", request.DepartmentId);
        await (await hr.PostWithKeyAsync(Path, request))
            .AssertProblemAsync(HttpStatusCode.Conflict, "hr_assignment_inactive_selection");
        Assert.Equal(before.ToArray(), (await HistoryAsync(request.EmployeeId)).ToArray());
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
