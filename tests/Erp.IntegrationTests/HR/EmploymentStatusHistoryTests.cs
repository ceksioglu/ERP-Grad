using System.Net;
using Erp.HR.Features;
using Erp.IntegrationTests.Infrastructure;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Npgsql;

namespace Erp.IntegrationTests.HR;

public sealed class EmploymentStatusHistoryTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const string EmploymentPath = "/api/hr/employments";
    private readonly HttpClient hr = api.LoginAs(ErpRoles.HR);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string StatusPath(int employeeId) => $"{EmploymentPath}/{employeeId}/status";

    private async Task<HttpResponseMessage> ChangeAsync(int employeeId, string status, Guid? key = null,
        int? expectedEmploymentId = null, string? expectedStatus = null, int? expectedStatusEventId = null)
    {
        var period = employeeId == int.MaxValue ? null : await PeriodAsync(employeeId);
        return await hr.PostWithKeyAsync(StatusPath(employeeId),
            new EmploymentStatusRequest(status, expectedEmploymentId ?? period?.EmploymentId ?? 1,
                expectedStatus ?? period?.Status ?? "ACTIVE", expectedStatusEventId ?? period?.StatusEventId ?? 0), key);
    }

    private async Task<Paged<EmploymentStatusEventView>> TimelineAsync(int employeeId, int page = 1, int size = 20) =>
        await (await hr.GetAsync($"{EmploymentPath}/{employeeId}/status-history?page={page}&pageSize={size}", Ct))
            .ReadAsync<Paged<EmploymentStatusEventView>>();

    private async Task<EmploymentPeriod> PeriodAsync(int employeeId) =>
        Assert.Single(await (await hr.GetAsync($"{EmploymentPath}/{employeeId}/history", Ct)).ReadAsync<EmploymentPeriod[]>());

    private Task<bool> IsActiveAsync(int employeeId) =>
        api.QueryAsync<bool>("SELECT is_active FROM core.employee WHERE employee_id = $1", employeeId);

    [Fact]
    public async Task Timeline_is_hr_only_persisted_paged_and_has_one_event_per_success_even_with_replays()
    {
        var employeeId = await api.CreateEmployeeAsync();
        var other = await api.CreateEmployeeAsync();
        var initial = await PeriodAsync(employeeId);
        var seededId = await api.QueryAsync<int>("SELECT employee_id FROM core.employee WHERE employee_no = 'E-0007'");
        Assert.Empty((await TimelineAsync(seededId)).Items);
        var actor = await api.QueryAsync<int>("SELECT employee_id FROM auth.user WHERE user_name = 'hr'");
        var actorCode = await api.QueryAsync<string>("SELECT employee_no FROM core.employee WHERE employee_id = $1", actor);
        Assert.Empty((await TimelineAsync(employeeId)).Items);
        var before = DateTime.UtcNow.AddSeconds(-2);
        var key = Guid.NewGuid();
        var paused = await ChangeAsync(employeeId, "ON_LEAVE", key, initial.EmploymentId, "ACTIVE", initial.StatusEventId);
        Assert.Equal(HttpStatusCode.OK, paused.StatusCode);
        var replay = await ChangeAsync(employeeId, "ON_LEAVE", key, initial.EmploymentId, "ACTIVE", initial.StatusEventId);
        Assert.Equal(await paused.ReadAsync<EmploymentPeriod>(), await replay.ReadAsync<EmploymentPeriod>());
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotent-Replayed")));
        await (await ChangeAsync(employeeId, "ACTIVE", expectedStatus: "SUSPENDED"))
            .AssertProblemAsync(HttpStatusCode.Conflict, "employment_status_stale");
        (await ChangeAsync(employeeId, "ACTIVE", expectedStatus: "ON_LEAVE")).EnsureSuccessStatusCode();
        (await ChangeAsync(employeeId, "SUSPENDED", expectedStatus: "ACTIVE")).EnsureSuccessStatusCode();
        (await ChangeAsync(employeeId, "ACTIVE", expectedStatus: "SUSPENDED")).EnsureSuccessStatusCode();
        var page = await TimelineAsync(employeeId, size: 2);
        Assert.Equal(4, page.Total);
        Assert.Equal(1, page.Page);
        Assert.Equal(2, page.PageSize);
        Assert.Equal(new[] { ("SUSPENDED", "ACTIVE"), ("ACTIVE", "SUSPENDED") },
            page.Items.Select(row => (row.PreviousStatus, row.NewStatus)));
        var older = await TimelineAsync(employeeId, page: 2, size: 2);
        Assert.Equal(4, older.Total);
        Assert.Equal(2, older.Page);
        Assert.Equal(new[] { ("ON_LEAVE", "ACTIVE"), ("ACTIVE", "ON_LEAVE") },
            older.Items.Select(row => (row.PreviousStatus, row.NewStatus)));
        var oldest = older.Items[1];
        Assert.Equal(("ACTIVE","ON_LEAVE"), (oldest.PreviousStatus, oldest.NewStatus));
        Assert.True(oldest.StatusEventId < page.Items[1].StatusEventId);
        Assert.All(page.Items.Concat(older.Items), row => {
            Assert.Equal((initial.EmploymentId, actor, actorCode),(row.EmploymentId, row.ActorEmployeeId, row.ActorEmployeeNo));
            Assert.InRange(row.OccurredAt, before, DateTime.UtcNow.AddSeconds(2));
        });
        Assert.Equal(4L, await api.QueryAsync<long>("SELECT count(*) FROM hr.employment_status_event WHERE employment_id = $1",initial.EmploymentId));
        Assert.Empty((await TimelineAsync(other)).Items);
        using var sales = api.LoginAs(ErpRoles.Sales);
        using var admin = api.LoginAs(ErpRoles.Admin);
        using var anonymous = api.Anonymous();
        var path = $"{EmploymentPath}/{employeeId}/status-history";
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(path, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.GetAsync(path, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await hr.GetAsync(path + "?pageSize=201", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await hr.GetAsync($"{EmploymentPath}/{int.MaxValue}/status-history", Ct)).StatusCode);
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Timeline_localizes_both_status_labels_without_changing_codes_or_paging()
    {
        var employeeId = await api.CreateEmployeeAsync();
        var period = await PeriodAsync(employeeId);
        (await ChangeAsync(employeeId, "ON_LEAVE")).EnsureSuccessStatusCode();
        (await ChangeAsync(employeeId, "ACTIVE")).EnsureSuccessStatusCode();
        (await ChangeAsync(employeeId, "SUSPENDED")).EnsureSuccessStatusCode();

        async Task<Paged<EmploymentStatusEventView>> ReadPageAsync(string language, int page)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"{EmploymentPath}/{employeeId}/status-history?page={page}&pageSize=1");
            request.Headers.AcceptLanguage.ParseAdd(language);
            using var response = await hr.SendAsync(request, Ct);
            return await response.ReadAsync<Paged<EmploymentStatusEventView>>();
        }

        foreach (var (page, previous, next, englishPrevious, englishNext, turkishPrevious, turkishNext) in new[]
        {
            (1, "ACTIVE", "SUSPENDED", "Active", "Suspended", "Aktif", "Askıda"),
            (2, "ON_LEAVE", "ACTIVE", "On leave", "Active", "İzinli", "Aktif"),
            (3, "ACTIVE", "ON_LEAVE", "Active", "On leave", "Aktif", "İzinli"),
        })
        {
            var english = await ReadPageAsync("en", page);
            var turkish = await ReadPageAsync("tr-TR", page);
            Assert.Equal((page, 1, 3), (english.Page, english.PageSize, english.Total));
            Assert.Equal((english.Page, english.PageSize, english.Total), (turkish.Page, turkish.PageSize, turkish.Total));
            var en = Assert.Single(english.Items);
            var tr = Assert.Single(turkish.Items);
            Assert.Equal((period.EmploymentId, previous, next), (en.EmploymentId, en.PreviousStatus, en.NewStatus));
            Assert.Equal((englishPrevious, englishNext), (en.PreviousStatusLabel, en.NewStatusLabel));
            Assert.Equal(en with { PreviousStatusLabel = turkishPrevious, NewStatusLabel = turkishNext }, tr);
        }
        Assert.Equal(3L, await api.QueryAsync<long>(
            "SELECT count(*) FROM hr.employment_status_event WHERE employment_id = $1", period.EmploymentId));
    }

    [Fact]
    public async Task Stale_open_period_id_cannot_change_employment_or_create_a_timeline_row()
    {
        var employeeId = await api.CreateEmployeeAsync();
        var initial = await PeriodAsync(employeeId);
        await (await ChangeAsync(employeeId, "ON_LEAVE", expectedEmploymentId: int.MaxValue, expectedStatus: "ACTIVE"))
            .AssertProblemAsync(HttpStatusCode.Conflict, "employment_status_stale");
        Assert.Equal(initial, await PeriodAsync(employeeId));
        Assert.True(await IsActiveAsync(employeeId));
        Assert.Empty((await TimelineAsync(employeeId)).Items);
    }

    [Fact]
    public async Task Direct_sql_can_insert_but_cannot_update_delete_or_truncate_status_events()
    {
        var employeeId = await api.CreateEmployeeAsync();
        var period = await PeriodAsync(employeeId);
        var actor = await api.QueryAsync<int>("SELECT employee_id FROM auth.user WHERE user_name = 'hr'");
        await api.ExecuteAsync(
            """
            INSERT INTO hr.employment_status_event
                (employment_id, actor_employee_id, occurred_at, previous_status, new_status)
            VALUES ($1, $2, clock_timestamp(), 'ACTIVE', 'ON_LEAVE')
            """, period.EmploymentId, actor);
        var evt = Assert.Single((await TimelineAsync(employeeId)).Items);

        foreach (var sql in new[]
        {
            "UPDATE hr.employment_status_event SET new_status = 'SUSPENDED' WHERE status_event_id = $1",
            "DELETE FROM hr.employment_status_event WHERE status_event_id = $1",
        })
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => api.ExecuteAsync(sql, evt.StatusEventId));
            Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
            Assert.Equal("posted_records_are_final", error.ConstraintName);
        }

        var truncate = await Assert.ThrowsAsync<PostgresException>(
            () => api.ExecuteAsync("TRUNCATE hr.employment_status_event"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, truncate.SqlState);
        Assert.Equal("posted_records_are_final", truncate.ConstraintName);
        Assert.Equal(evt, Assert.Single((await TimelineAsync(employeeId)).Items));
    }

    [Fact]
    public async Task Status_event_insert_failure_rolls_back_employee_and_leaves_same_key_available()
    {
        var employeeId = await api.CreateEmployeeAsync();
        var initial = await PeriodAsync(employeeId);
        var key = Guid.NewGuid();
        await api.ExecuteAsync(
            """
            CREATE FUNCTION hr.reject_status_event_fixture() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
              RAISE EXCEPTION 'test only event failure';
            END; $$;
            CREATE TRIGGER reject_status_event_fixture BEFORE INSERT ON hr.employment_status_event
                FOR EACH ROW EXECUTE FUNCTION hr.reject_status_event_fixture();
            """);
        try
        {
            Assert.Equal(HttpStatusCode.InternalServerError,
                (await ChangeAsync(employeeId, "ON_LEAVE", key, initial.EmploymentId, "ACTIVE", initial.StatusEventId)).StatusCode);
            Assert.Equal(initial, await PeriodAsync(employeeId));
            Assert.True(await IsActiveAsync(employeeId));
            Assert.Empty((await TimelineAsync(employeeId)).Items);
            Assert.Equal(0L, await api.QueryAsync<long>("SELECT count(*) FROM api.idempotency_key WHERE key=$1",key));
        }
        finally
        {
            await api.ExecuteAsync("DROP TRIGGER reject_status_event_fixture ON hr.employment_status_event; DROP FUNCTION hr.reject_status_event_fixture();");
        }
        (await ChangeAsync(employeeId, "ON_LEAVE", key, initial.EmploymentId, "ACTIVE", initial.StatusEventId)).EnsureSuccessStatusCode();
        Assert.Single((await TimelineAsync(employeeId)).Items);
        Assert.False(await IsActiveAsync(employeeId));
        await api.AssertConsistentAsync();
    }

}
