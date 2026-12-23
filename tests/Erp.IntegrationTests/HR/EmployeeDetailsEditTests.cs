using System.Net;
using System.Net.Http.Json;
using Erp.HR.Features;
using Erp.IntegrationTests.Infrastructure;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.HR;

public sealed class EmployeeDetailsEditTests(ErpApi api) : IClassFixture<ErpApi>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string Route(int id) => $"/api/hr/employees/{id}/details";

    [Fact]
    public async Task HR_corrects_only_the_identity_details_of_an_employee_with_an_account()
    {
        using var hr = api.LoginAs(ErpRoles.HR);
        using var started = await hr.GetAsync("/api/auth/me", Ct);
        Assert.Equal(HttpStatusCode.OK, started.StatusCode);
        var id = await api.QueryAsync<int>("SELECT e.employee_id FROM core.employee e JOIN auth.\"user\" u ON u.employee_id=e.employee_id WHERE e.employee_no='E-0002'");
        var before = await ProtectedState(id);
        var input = new EmployeeDetailsEditRequest("  Corrected  ", "Surname", " details-qa@example.test ", " 12345 ", await Expected(id));
        using var first = await hr.PutAsJsonAsync(Route(id), input, Ct);
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        using var again = await hr.PutAsJsonAsync(Route(id), input, Ct);
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
        Assert.Equal("Corrected|Surname|details-qa@example.test|12345", await ContactState(id));
        Assert.Equal(before, await ProtectedState(id));
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task Admin_can_clear_optional_details_on_a_former_employee_without_rehiring()
    {
        using var admin = api.LoginAs(ErpRoles.Admin);
        var id = await api.CreateEmployeeAsync(isActive: false);
        await api.ExecuteAsync("UPDATE hr.employment SET status='TERMINATED', left_on=CURRENT_DATE-1, leaving_reason='RESIGNED' WHERE employee_id=$1", id);
        var before = await ProtectedState(id);
        using var response = await admin.PutAsJsonAsync(Route(id), new EmployeeDetailsEditRequest("Former", "Employee", "  ", "", await Expected(id)), Ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("Former|Employee|<null>|<null>", await ContactState(id));
        Assert.Equal(before, await ProtectedState(id));
    }

    [Fact]
    public async Task Wrong_role_bad_details_missing_employee_and_duplicate_email_leave_contact_unchanged()
    {
        var id = await api.CreateEmployeeAsync();
        var before = await ContactState(id);
        using var hr = api.LoginAs(ErpRoles.HR);
        using var sales = api.LoginAs(ErpRoles.Sales);
        var valid = new EmployeeDetailsEditRequest("First", "Last", null, null, await Expected(id));
        using var forbidden = await sales.PutAsJsonAsync(Route(id), valid, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using var invalid = await hr.PutAsJsonAsync(Route(id), valid with { FirstName = "  ", Email = "not-an-email", Phone = new string('4', 21) }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var missing = await hr.PutAsJsonAsync(Route(int.MaxValue), valid, Ct);
        await missing.AssertProblemAsync(HttpStatusCode.NotFound, "employee_not_found");
        var other = await api.QueryAsync<string>("SELECT email FROM core.employee WHERE employee_id<>$1 AND email IS NOT NULL ORDER BY employee_id LIMIT 1", id);
        Assert.NotNull(other);
        using var duplicate = await hr.PutAsJsonAsync(Route(id), valid with { Email = other }, Ct);
        await duplicate.AssertProblemAsync(HttpStatusCode.Conflict, "employee_email_taken");
        Assert.Equal(before, await ContactState(id));
    }

    [Fact]
    public async Task Two_editors_with_the_same_snapshot_cannot_overwrite_one_another()
    {
        var id = await api.CreateEmployeeAsync();
        var expected = await Expected(id);
        using var hr = api.LoginAs(ErpRoles.HR);
        using var admin = api.LoginAs(ErpRoles.Admin);
        using var startHr = await hr.GetAsync("/api/auth/me", Ct);
        using var startAdmin = await admin.GetAsync("/api/auth/me", Ct);
        var a = new EmployeeDetailsEditRequest("ParallelA", expected.LastName, expected.Email, expected.Phone, expected);
        var b = a with { FirstName = "ParallelB" };
        var pair = await Task.WhenAll(hr.PutAsJsonAsync(Route(id), a, Ct), admin.PutAsJsonAsync(Route(id), b, Ct));
        using var first = pair[0];
        using var second = pair[1];
        Assert.Equal(new[] { HttpStatusCode.NoContent, HttpStatusCode.Conflict }, pair.Select(r => r.StatusCode).Order().ToArray());
        await (pair[0].StatusCode == HttpStatusCode.Conflict ? pair[0] : pair[1])
                .AssertProblemAsync(HttpStatusCode.Conflict, "employee_details_changed");
        Assert.Equal(pair[0].StatusCode == HttpStatusCode.NoContent ? "ParallelA" : "ParallelB",
                await api.QueryAsync<string>("SELECT first_name FROM core.employee WHERE employee_id=$1", id));
        await api.AssertConsistentAsync();
    }

    private async Task<ExpectedEmployeeDetails> Expected(int id)
    {
        using var hr = api.LoginAs(ErpRoles.HR);
        using var response = await hr.GetAsync($"/api/employees/{id}", Ct);
        return await response.ReadAsync<ExpectedEmployeeDetails>();
    }

    private Task<string> ContactState(int id) => api.QueryAsync<string>(
        "SELECT concat_ws('|',first_name,last_name,coalesce(email,'<null>'),coalesce(phone,'<null>')) FROM core.employee WHERE employee_id=$1", id);

    private Task<string> ProtectedState(int id) => api.QueryAsync<string>(
        """
        SELECT e.employee_no || '|' || e.is_active::text || '|' ||
           (SELECT coalesce(jsonb_agg(to_jsonb(h) ORDER BY h.employment_id),'[]'::jsonb)::text FROM hr.employment h WHERE h.employee_id=e.employee_id) || '|' ||
           (SELECT coalesce(jsonb_agg(to_jsonb(u) - 'password_hash' ORDER BY u.id),'[]'::jsonb)::text FROM auth."user" u WHERE u.employee_id=e.employee_id)
        FROM core.employee e WHERE e.employee_id=$1
        """, id);
}
