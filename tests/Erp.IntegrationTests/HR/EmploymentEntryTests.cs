using System.Net;
using Erp.HR.Features;
using Erp.IntegrationTests.Infrastructure;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.HR;

public sealed class EmploymentEntryTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const string Path = "/api/hr/employments";
    private const string AssignmentPath = "/api/hr/assignments";
    private readonly HttpClient hr = api.LoginAs(ErpRoles.HR);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<AssignmentOptions> OptionsAsync() =>
        await (await hr.GetAsync(AssignmentPath + "/options", Ct)).ReadAsync<AssignmentOptions>();

    private static HireRequest NewHire(DateOnly hiredOn) =>
        new("  HR  ", "Hire Test", $"hire-{Guid.NewGuid():N}@example.test", " 0123 ", hiredOn);

    private static string RehirePath(int employeeId) => $"{Path}/{employeeId}/rehire";

    private async Task<List<EmploymentPeriod>> HistoryAsync(int employeeId) =>
        await (await hr.GetAsync($"{Path}/{employeeId}/history", Ct)).ReadAsync<List<EmploymentPeriod>>();

    private async Task<EmploymentSaved> HireAsync(HireRequest input)
    {
        var response = await hr.PostWithKeyAsync(Path, input);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadAsync<EmploymentSaved>();
    }

    private Task CloseFixtureAsync(EmploymentSaved saved, DateOnly leftOn, string status = "TERMINATED") =>
        api.ExecuteAsync(
            """
            WITH period AS (
                UPDATE hr.employment SET left_on = $2, status = $3,
                    leaving_reason = CASE WHEN $3 = 'RETIRED' THEN 'RETIRED' ELSE 'RESIGNED' END
                WHERE employment_id = $1 RETURNING employee_id
            )
            UPDATE core.employee SET is_active = FALSE
            WHERE employee_id IN (SELECT employee_id FROM period)
            """, saved.EmploymentId, leftOn, status);

    [Fact]
    public async Task Rehire_choices_include_only_closed_former_employees_and_are_hr_only()
    {
        var today = (await OptionsAsync()).Today;
        var retired = await HireAsync(NewHire(today.AddDays(-10)));
        var active = await HireAsync(NewHire(today.AddDays(-10)));
        var departedToday = await HireAsync(NewHire(today.AddDays(-10)));
        var onLeave = await api.CreateEmployeeAsync(isActive: false, employmentStatus: "ON_LEAVE", hiredOn: today.AddDays(-10));
        var left = today.AddDays(-5);
        await CloseFixtureAsync(retired, left, "RETIRED");
        await CloseFixtureAsync(departedToday, today);
        var response = await hr.GetAsync(Path + "/rehire-options", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var list = await response.ReadAsync<List<RehireChoice>>();
        var entry = Assert.Single(list, worker => worker.EmployeeId == retired.EmployeeId);
        Assert.Equal((retired.EmployeeNo, left), (entry.EmployeeNo, entry.LeftOn));
        Assert.DoesNotContain(list, worker => worker.EmployeeId == active.EmployeeId || worker.EmployeeId == onLeave || worker.EmployeeId == departedToday.EmployeeId);
        using var sales = api.LoginAs(ErpRoles.Sales);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.GetAsync(Path + "/rehire-options", Ct)).StatusCode);
    }

    [Fact]
    public async Task Employee_history_choices_include_hires_without_assignments()
    {
        var today = (await OptionsAsync()).Today;
        var saved = await HireAsync(NewHire(today));
        var option = Assert.Single((await OptionsAsync()).HistoryEmployees, row => row.Id == saved.EmployeeId);
        Assert.Equal(saved.EmployeeNo, option.Code);
        Assert.Empty(await (await hr.GetAsync($"{AssignmentPath}/history/{saved.EmployeeId}", Ct))
            .ReadAsync<List<AssignmentHistoryRow>>());
        var period = Assert.Single(await HistoryAsync(saved.EmployeeId));
        Assert.Equal(saved.EmploymentId, period.EmploymentId);
    }

    [Fact]
    public async Task Hire_creates_one_employee_and_period_and_replays_same_key()
    {
        var input = NewHire((await OptionsAsync()).Today);
        var key = Guid.NewGuid();
        var responses = await Http.ParallelAsync(4, _ => hr.PostWithKeyAsync(Path, input, key));
        foreach (var response in responses)
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var saved = await responses[0].ReadAsync<EmploymentSaved>();
        foreach (var response in responses.Skip(1))
            Assert.Equal(saved, await response.ReadAsync<EmploymentSaved>());

        Assert.StartsWith("E-", saved.EmployeeNo);
        Assert.Equal("ACTIVE", saved.Status);
        Assert.Equal("Active", saved.StatusLabel);
        Assert.Equal($"/api/hr/employments/{saved.EmployeeId}/history", responses[0].Headers.Location?.AbsolutePath);
        Assert.Equal(1L, await api.QueryAsync<long>("SELECT count(*) FROM core.employee WHERE email = $1", input.Email!));
        Assert.True(await api.QueryAsync<bool>("SELECT is_active FROM core.employee WHERE employee_id = $1", saved.EmployeeId));
        Assert.Equal("HR", await api.QueryAsync<string>("SELECT first_name FROM core.employee WHERE employee_id = $1", saved.EmployeeId));
        Assert.Equal("0123", await api.QueryAsync<string>("SELECT phone FROM core.employee WHERE employee_id = $1", saved.EmployeeId));
        var period = Assert.Single(await HistoryAsync(saved.EmployeeId));
        Assert.Equal(saved.EmploymentId, period.EmploymentId);
        Assert.Equal(saved.HiredOn, period.HiredOn);
        Assert.Equal("Active", period.StatusLabel);
        Assert.Null(period.LeftOn);
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Rejects_pre_1950_hire_without_creating_employee()
    {
        var invalid = NewHire(new DateOnly(26, 12, 14));
        await (await hr.PostWithKeyAsync(Path, invalid)).AssertProblemAsync(HttpStatusCode.Conflict, "hr_employment_hire_date");
        Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM core.employee WHERE email = $1", invalid.Email!));
        var valid = NewHire(new DateOnly(1950, 1, 1));
        var key = Guid.NewGuid();
        var original = await hr.PostWithKeyAsync(Path, valid, key);
        Assert.Equal(HttpStatusCode.Created, original.StatusCode);
        var saved = await original.ReadAsync<EmploymentSaved>();
        Assert.Equal("ACTIVE", saved.Status);
        Assert.Equal("Active", saved.StatusLabel);

        using var turkish = api.LoginAs(ErpRoles.HR);
        turkish.DefaultRequestHeaders.AcceptLanguage.ParseAdd("tr-TR");
        var replay = await turkish.PostWithKeyAsync(Path, valid, key);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        var localized = await replay.ReadAsync<EmploymentSaved>();
        Assert.Equal(saved with { StatusLabel = "Aktif" }, localized);
        Assert.Equal(1L, await api.QueryAsync<long>("SELECT count(*) FROM core.employee WHERE email = $1", valid.Email!));
    }

    [Fact]
    public async Task Rejects_future_hire_and_duplicate_email_without_extra_rows()
    {
        var today = (await OptionsAsync()).Today;
        var future = NewHire(today.AddDays(1));
        await (await hr.PostWithKeyAsync(Path, future)).AssertProblemAsync(HttpStatusCode.Conflict, "hr_employment_hire_date");
        Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM core.employee WHERE email = $1", future.Email!));

        var input = NewHire(today);
        var saved = await HireAsync(input);
        await (await hr.PostWithKeyAsync(Path, input)).AssertProblemAsync(HttpStatusCode.Conflict, "employee_email_taken");
        Assert.Equal(1L, await api.QueryAsync<long>("SELECT count(*) FROM core.employee WHERE email = $1", input.Email!));
        Assert.Single(await HistoryAsync(saved.EmployeeId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "HR-6")]
    public async Task Rehire_keeps_same_employee_and_prior_period_and_restores_assignment_eligibility()
    {
        var options = await OptionsAsync();
        var first = await HireAsync(NewHire(options.Today.AddDays(-20)));
        var firstAssignment = await hr.PostWithKeyAsync(AssignmentPath, new AssignmentRequest(first.EmployeeId,
            options.Departments[0].Id, options.Positions[0].Id, null, first.HiredOn));
        Assert.Equal(HttpStatusCode.Created, firstAssignment.StatusCode);
        var oldAssignment = await firstAssignment.ReadAsync<AssignmentSaved>();
        var leftOn = options.Today.AddDays(-5);
        await api.ExecuteAsync("UPDATE hr.assignment SET ends_on = $1 WHERE assignment_id = $2", leftOn, oldAssignment.AssignmentId);
        await CloseFixtureAsync(first, leftOn, "RETIRED");

        var act = new AssignmentRequest(first.EmployeeId, options.Departments[0].Id, options.Positions[0].Id, null, options.Today);
        await (await hr.PostWithKeyAsync(AssignmentPath, act)).AssertProblemAsync(HttpStatusCode.Conflict, "hr_assignment_employee_date");
        var rehire = new RehireRequest(leftOn.AddDays(1));
        var key = Guid.NewGuid();
        var response = await hr.PostWithKeyAsync(RehirePath(first.EmployeeId), rehire, key);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var second = await response.ReadAsync<EmploymentSaved>();
        Assert.Equal(second, await (await hr.PostWithKeyAsync(RehirePath(first.EmployeeId), rehire, key)).ReadAsync<EmploymentSaved>());
        Assert.Equal((first.EmployeeId, first.EmployeeNo), (second.EmployeeId, second.EmployeeNo));
        Assert.NotEqual(first.EmploymentId, second.EmploymentId);
        Assert.True(await api.QueryAsync<bool>("SELECT is_active FROM core.employee WHERE employee_id = $1", first.EmployeeId));

        var history = await HistoryAsync(first.EmployeeId);
        Assert.Equal(new[] { second.EmploymentId, first.EmploymentId }, history.Select(period => period.EmploymentId));
        Assert.Equal(("RETIRED", (DateOnly?)leftOn), (history[1].Status, history[1].LeftOn));
        var newAssignment = await hr.PostWithKeyAsync(AssignmentPath, act);
        Assert.Equal(HttpStatusCode.Created, newAssignment.StatusCode);
        Assert.Equal(first.EmploymentId, await api.QueryAsync<int>("SELECT employment_id FROM hr.assignment WHERE assignment_id = $1", oldAssignment.AssignmentId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    [Trait("Rule", "HR-6")]
    public async Task Rejects_open_employment_and_dates_in_the_old_period_or_future()
    {
        var today = (await OptionsAsync()).Today;
        var first = await HireAsync(NewHire(today.AddDays(-20)));
        var route = RehirePath(first.EmployeeId);
        await (await hr.PostWithKeyAsync(route, new RehireRequest(today)))
            .AssertProblemAsync(HttpStatusCode.Conflict, "hr_employment_not_separated");
        var onLeave = await api.CreateEmployeeAsync(isActive: false, employmentStatus: "ON_LEAVE", hiredOn: today.AddDays(-10));
        await (await hr.PostWithKeyAsync(RehirePath(onLeave), new RehireRequest(today)))
            .AssertProblemAsync(HttpStatusCode.Conflict, "hr_employment_not_separated");
        var leave = today.AddDays(-5);
        await CloseFixtureAsync(first, leave);
        foreach (var bad in new[] { leave.AddDays(-1), leave })
            await (await hr.PostWithKeyAsync(route, new RehireRequest(bad))).AssertProblemAsync(HttpStatusCode.Conflict, "hr_employment_rehire_date");
        await (await hr.PostWithKeyAsync(route, new RehireRequest(today.AddDays(1))))
            .AssertProblemAsync(HttpStatusCode.Conflict, "hr_employment_hire_date");
        Assert.False(await api.QueryAsync<bool>("SELECT is_active FROM core.employee WHERE employee_id = $1", first.EmployeeId));
        Assert.Single(await HistoryAsync(first.EmployeeId));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Twenty_distinct_rehire_attempts_create_one_period_and_reject_the_rest()
    {
        var today = (await OptionsAsync()).Today;
        var first = await HireAsync(NewHire(today.AddDays(-20)));
        await CloseFixtureAsync(first, today.AddDays(-5));
        var results = await Http.ParallelAsync(20, _ => hr.PostWithKeyAsync(RehirePath(first.EmployeeId), new RehireRequest(today)));
        Assert.Single(results, result => result.StatusCode == HttpStatusCode.Created);
        foreach (var rejection in results.Where(r => r.StatusCode != HttpStatusCode.Created))
            await rejection.AssertProblemAsync(HttpStatusCode.Conflict, "hr_employment_not_separated");
        Assert.Equal(2, (await HistoryAsync(first.EmployeeId)).Count);
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Hr_insert_failure_rolls_back_core_creation_reactivation_and_success_keys()
    {
        const string hireEmail = "hire-rollback-fixture@example.test";
        const string rehireEmail = "rehire-rollback-fixture@example.test";
        var today = (await OptionsAsync()).Today;
        var original = await HireAsync(NewHire(today.AddDays(-20)) with { Email = rehireEmail });
        await CloseFixtureAsync(original, today.AddDays(-5));
        var oldHistory = await HistoryAsync(original.EmployeeId);
        var hire = NewHire(today) with { Email = hireEmail };
        var rehire = new RehireRequest(today);
        var hireKey = Guid.NewGuid();
        var rehireKey = Guid.NewGuid();

        // Each test class owns a disposable PostgreSQL database. Fail only these fixture inserts,
        // and only with the expected error if the Core write ran earlier in the same transaction.
        await api.ExecuteAsync(
            """
            CREATE FUNCTION hr.reject_employment_rollback_fixture() RETURNS trigger
            LANGUAGE plpgsql AS $fixture$
            DECLARE saved_email text; saved_active boolean;
            BEGIN
                SELECT c.email, c.is_active INTO saved_email, saved_active
                FROM core.employee c WHERE c.employee_id = NEW.employee_id;
                IF saved_email IN ('hire-rollback-fixture@example.test', 'rehire-rollback-fixture@example.test') THEN
                    IF saved_active IS DISTINCT FROM TRUE THEN
                        RAISE EXCEPTION 'Fixture expected the Core write before the HR insert';
                    END IF;
                    RAISE EXCEPTION USING
                        ERRCODE = '23P01', SCHEMA = 'hr', TABLE = 'employment',
                        CONSTRAINT = 'employment_no_overlap', MESSAGE = 'Controlled HR test failure';
                END IF;
                RETURN NEW;
            END;
            $fixture$;
            CREATE TRIGGER reject_employment_rollback_fixture
            BEFORE INSERT ON hr.employment FOR EACH ROW
            EXECUTE FUNCTION hr.reject_employment_rollback_fixture();
            """);

        try
        {
            await (await hr.PostWithKeyAsync(Path, hire, hireKey))
                .AssertProblemAsync(HttpStatusCode.Conflict, "hr_employment_rehire_date");
            await (await hr.PostWithKeyAsync(RehirePath(original.EmployeeId), rehire, rehireKey))
                .AssertProblemAsync(HttpStatusCode.Conflict, "hr_employment_rehire_date");

            Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM core.employee WHERE email = $1", hireEmail));
            Assert.Equal(0L, await api.QueryAsync<long>(
                """
                SELECT count(*) FROM hr.employment e JOIN core.employee c USING (employee_id)
                WHERE c.email = $1
                """, hireEmail));
            Assert.False(await api.QueryAsync<bool>("SELECT is_active FROM core.employee WHERE employee_id = $1", original.EmployeeId));
            Assert.Equal(oldHistory.ToArray(), (await HistoryAsync(original.EmployeeId)).ToArray());
            Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM api.idempotency_key WHERE key IN ($1, $2)", hireKey, rehireKey));
            await api.AssertConsistentAsync();
        }
        finally
        {
            await api.ExecuteAsync(
                """
                DROP TRIGGER reject_employment_rollback_fixture ON hr.employment;
                DROP FUNCTION hr.reject_employment_rollback_fixture();
                """);
        }

        var acceptedHire = await hr.PostWithKeyAsync(Path, hire, hireKey);
        var acceptedRehire = await hr.PostWithKeyAsync(RehirePath(original.EmployeeId), rehire, rehireKey);
        Assert.Equal(HttpStatusCode.Created, acceptedHire.StatusCode);
        Assert.Equal(HttpStatusCode.Created, acceptedRehire.StatusCode);
        Assert.Equal(1L, await api.QueryAsync<long>("SELECT count(*) FROM core.employee WHERE email = $1", hireEmail));
        Assert.Equal(2, (await HistoryAsync(original.EmployeeId)).Count);
        Assert.Equal(2L, await api.QueryAsync<long>("SELECT count(*) FROM api.idempotency_key WHERE key IN ($1, $2)", hireKey, rehireKey));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Sales_cannot_hire_rehire_or_read_employment_history()
    {
        var today = (await OptionsAsync()).Today;
        using var sales = api.LoginAs(ErpRoles.Sales);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.PostWithKeyAsync(Path, NewHire(today))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.PostWithKeyAsync(RehirePath(1), new RehireRequest(today))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.GetAsync($"{Path}/1/history", Ct)).StatusCode);
    }
}
