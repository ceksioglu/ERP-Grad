using System.Net;
using Erp.HR.Features;
using Erp.IntegrationTests.Infrastructure;
using Erp.Shared.Users;
using Npgsql;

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
    public async Task History_reports_exact_codes_for_a_duplicate_title_and_a_renamed_department()
    {
        var request = await RequestAsync();
        var options = await OptionsAsync();
        var seed = options.Positions.Single(p => p.Code == "POS-09");
        var customCode = $"HR-{Guid.NewGuid():N}"[..10];
        var customPosition = await api.QueryAsync<int>(
            "INSERT INTO hr.position (position_code, position_title) VALUES ($1, $2) RETURNING position_id",
            customCode, seed.Label);
        var departmentCode = $"HR-{Guid.NewGuid():N}"[..10];
        var department = await api.QueryAsync<int>(
            "INSERT INTO core.department (department_code, department_name) VALUES ($1, $2) RETURNING department_id",
            departmentCode, $"Original department {Guid.NewGuid():N}");
        var response = await hr.PostWithKeyAsync(Path, request with
        {
            DepartmentId = department, PositionId = customPosition
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var saved = await response.ReadAsync<AssignmentSaved>();
        var renamed = $"Renamed department {Guid.NewGuid():N}";
        await api.ExecuteAsync("UPDATE core.department SET department_name = $1 WHERE department_id = $2",
            renamed, department);
        var current = Assert.Single(await HistoryAsync(request.EmployeeId), r => r.AssignmentId == saved.AssignmentId);
        Assert.Equal((departmentCode, renamed), (current.DepartmentCode, current.Department));
        Assert.Equal((customCode, seed.Label), (current.PositionCode, current.Position));
        Assert.NotEqual(seed.Code, current.PositionCode);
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
    [Trait("Rule", "HR-8")]
    public async Task Transfer_waits_for_department_deactivation_and_preserves_existing_assignment()
    {
        var ct = TestContext.Current.CancellationToken;
        var request = await RequestAsync();
        var before = Assert.Single(await HistoryAsync(request.EmployeeId));
        var department = await api.QueryAsync<int>(
            """
            INSERT INTO core.department (department_code, department_name)
            VALUES ($1, $2) RETURNING department_id
            """,
            $"HR-{Guid.NewGuid():N}"[..10], $"HR closing test {Guid.NewGuid():N}");
        request = request with { DepartmentId = department };

        await using var closer = new NpgsqlConnection(api.ConnectionString);
        await closer.OpenAsync(ct);
        await using var closing = await closer.BeginTransactionAsync(ct);
        await using var deactivate = new NpgsqlCommand(
            "UPDATE core.department SET is_active = FALSE WHERE department_id = $1", closer, closing);
        deactivate.Parameters.Add(new() { Value = department });
        Assert.Equal(1, await deactivate.ExecuteNonQueryAsync(ct));

        var transfer = hr.PostWithKeyAsync(Path, request);
        await using var observer = new NpgsqlConnection(api.ConnectionString);
        await observer.OpenAsync(ct);
        await using var blockingCheck = new NpgsqlCommand(
            """
            SELECT EXISTS (
                SELECT 1 FROM pg_stat_activity
                WHERE datname = current_database()
                  AND query LIKE '%FOR SHARE%'
                  AND $1 = ANY(pg_blocking_pids(pid))
            )
            """, observer);
        blockingCheck.Parameters.Add(new() { Value = closer.ProcessID });
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var sawDepartmentLock = false;
        while (!transfer.IsCompleted && !timeout.IsCancellationRequested)
        {
            sawDepartmentLock = (bool)(await blockingCheck.ExecuteScalarAsync(ct))!;
            if (sawDepartmentLock)
                break;
            await Task.Delay(25, ct);
        }

        await closing.CommitAsync(ct);
        using var response = await transfer.WaitAsync(TimeSpan.FromSeconds(15), ct);
        await response.AssertProblemAsync(HttpStatusCode.Conflict, "hr_assignment_inactive_selection");
        Assert.True(sawDepartmentLock, "The assignment must wait for the department row lock.");
        Assert.False(await api.QueryAsync<bool>(
            "SELECT is_active FROM core.department WHERE department_id = $1", department));
        Assert.Equal(before, Assert.Single(await HistoryAsync(request.EmployeeId)));
        Assert.Null(before.EndsOn);
        Assert.Equal(0, await api.QueryAsync<long>(
            "SELECT count(*) FROM hr.assignment WHERE department_id = $1", department));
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
    [Trait("Rule", "HR-10")]
    public async Task Rejects_a_cycle_through_a_managers_transferred_assignment()
    {
        var a = await RequestAsync();
        var manager = await RequestAsync();
        var x = await RequestAsync();
        var today = x.StartsOn!.Value;
        var originalX = Assert.Single(await HistoryAsync(x.EmployeeId));
        var currentA = await TransferAsync(a, today.AddDays(-5),
            Assert.Single(await HistoryAsync(manager.EmployeeId)).AssignmentId);
        await TransferAsync(manager, today.AddDays(-3), originalX.AssignmentId);

        var result = await hr.PostWithKeyAsync(Path, x with { SupervisorAssignmentId = currentA.AssignmentId });
        await result.AssertProblemAsync(HttpStatusCode.Conflict, "hr_assignment_supervisor_cycle");
        Assert.Equal(originalX, Assert.Single(await HistoryAsync(x.EmployeeId)));
        await api.AssertConsistentAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Rule", "HR-10")]
    public async Task Backdated_transfer_checks_later_edges_only_when_their_dates_overlap(bool overlap)
    {
        var a = await RequestAsync();
        var manager = await RequestAsync();
        var intermediary = await RequestAsync();
        var x = await RequestAsync();
        var today = x.StartsOn!.Value;
        var originalX = Assert.Single(await HistoryAsync(x.EmployeeId));
        var activeA = await TransferAsync(a, today.AddDays(-12),
            Assert.Single(await HistoryAsync(manager.EmployeeId)).AssignmentId);
        var intermediaryPeriod = await TransferAsync(intermediary, today.AddDays(-11), originalX.AssignmentId);
        if (!overlap)
            await TransferAsync(a, today.AddDays(-4), null);
        await TransferAsync(manager, today.AddDays(-3), intermediaryPeriod.AssignmentId);

        var result = await hr.PostWithKeyAsync(Path, x with
        { StartsOn = today.AddDays(-8), SupervisorAssignmentId = activeA.AssignmentId });
        if (overlap)
        {
            await result.AssertProblemAsync(HttpStatusCode.Conflict, "hr_assignment_supervisor_cycle");
            Assert.Equal(originalX, Assert.Single(await HistoryAsync(x.EmployeeId)));
        }
        else
        {
            Assert.Equal(HttpStatusCode.Created, result.StatusCode);
            Assert.Equal(2, (await HistoryAsync(x.EmployeeId)).Count);
        }
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "HR-10")]
    public async Task Accepts_after_a_historical_chain_has_ended_but_not_on_its_last_day()
    {
        var b = await RequestAsync();
        var manager = await RequestAsync();
        var y = await RequestAsync();
        var today = y.StartsOn!.Value;
        var originalY = Assert.Single(await HistoryAsync(y.EmployeeId));
        var historicalManager = await TransferAsync(manager, today.AddDays(-6), originalY.AssignmentId);
        var currentB = await TransferAsync(b, today.AddDays(-5), historicalManager.AssignmentId);
        await TransferAsync(manager, today, null);

        var atBoundary = await hr.PostWithKeyAsync(Path, y with
        { StartsOn = today.AddDays(-1), SupervisorAssignmentId = currentB.AssignmentId });
        await atBoundary.AssertProblemAsync(HttpStatusCode.Conflict, "hr_assignment_supervisor_cycle");
        Assert.Equal(originalY, Assert.Single(await HistoryAsync(y.EmployeeId)));

        var saved = await TransferAsync(y, today, currentB.AssignmentId);
        var currentY = Assert.Single(await HistoryAsync(y.EmployeeId), row => row.EndsOn is null);
        Assert.Equal(saved.AssignmentId, currentY.AssignmentId);
        Assert.Equal("Integration Fixture", currentY.Supervisor);
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task History_without_a_supervisor_returns_json_null()
    {
        var employee = await RequestAsync();
        var response = await hr.GetAsync(Path + "/history/" + employee.EmployeeId, TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        using var json = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var row = Assert.Single(json.RootElement.EnumerateArray());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, row.GetProperty("supervisor").ValueKind);
    }

    private async Task<AssignmentSaved> TransferAsync(AssignmentRequest request, DateOnly date, int? supervisor)
    {
        var response = await hr.PostWithKeyAsync(Path, request with { StartsOn = date, SupervisorAssignmentId = supervisor });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadAsync<AssignmentSaved>();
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
