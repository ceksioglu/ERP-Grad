using Erp.IntegrationTests.Infrastructure;
using Erp.Shared.Errors;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.IntegrationTests.HR;

/// <summary>Test the HR constraint fallback against real PostgreSQL, independently of the complete-modules gate.</summary>
public sealed class HrConstraintCatalogueTests(ErpApi api) : IClassFixture<ErpApi>
{
    private const string Assignment = " WHERE assignment_id = (SELECT min(assignment_id) FROM hr.assignment)";
    private const string Employment = " WHERE employment_id = (SELECT min(employment_id) FROM hr.employment WHERE left_on IS NULL)";
    private ErrorCatalogue Catalogue => api.Services.GetRequiredService<ErrorCatalogue>();

    [Theory]
    [InlineData("assignment_dates", "hr_assignment_invalid_dates", "UPDATE hr.assignment SET ends_on = starts_on - 1" + Assignment)]
    [InlineData("assignment_not_own_supervisor", "hr_assignment_supervisor_cycle", "UPDATE hr.assignment SET supervisor_assignment_id = assignment_id" + Assignment)]
    [InlineData("employment_dates", "hr_employment_invalid_dates", "UPDATE hr.employment SET left_on = hired_on - 1, leaving_reason = 'TERMINATED', status = 'TERMINATED'" + Employment)]
    [InlineData("employment_leaving_reason_check", "hr_employment_separation_reason", "UPDATE hr.employment SET left_on = hired_on, leaving_reason = 'BOGUS', status = 'TERMINATED'" + Employment)]
    [InlineData("employment_status_check", "hr_employment_invalid_status", "UPDATE hr.employment SET status = 'BOGUS'" + Employment)]
    [InlineData("employment_status_event_transition", "hr_employment_invalid_transition", "INSERT INTO hr.employment_status_event (employment_id, actor_employee_id, occurred_at, previous_status, new_status) SELECT employment_id, employee_id, now(), 'ACTIVE', 'ACTIVE' FROM hr.employment ORDER BY employment_id LIMIT 1")]
    [InlineData("leaving_has_reason", "hr_employment_invalid_closure", "UPDATE hr.employment SET left_on = hired_on, status = 'TERMINATED', leaving_reason = NULL" + Employment)]
    [InlineData("leaving_has_status", "hr_employment_invalid_closure", "UPDATE hr.employment SET left_on = hired_on, status = 'ACTIVE', leaving_reason = 'RESIGNED'" + Employment)]
    [InlineData("retired_has_reason", "hr_employment_invalid_closure", "UPDATE hr.employment SET left_on = hired_on, status = 'RETIRED', leaving_reason = 'RESIGNED'" + Employment)]
    public async Task A_database_guard_has_a_specific_localized_business_error(string constraint, string code, string sql)
    {
        // Only a disposable seeded DB is touched; each statement must fail without saving.
        var violation = await Assert.ThrowsAsync<PostgresException>(() => api.ExecuteAsync(sql));
        Assert.Equal(PostgresErrorCodes.CheckViolation, violation.SqlState);
        Assert.Equal("hr", violation.SchemaName);
        Assert.Equal(constraint, violation.ConstraintName);
        var mapped = Catalogue.Find(violation);
        Assert.NotNull(mapped);
        Assert.Equal(code, mapped.Code);
        Assert.Equal(409, mapped.Status);
    }

    [Fact]
    public async Task Every_hr_check_unique_and_exclusion_constraint_is_classified_without_claiming_module_completion()
    {
        var actual = new List<string>();
        await using var connection = new NpgsqlConnection(api.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var query = new NpgsqlCommand(
            "SELECT 'hr.' || c.conname FROM pg_constraint c JOIN pg_namespace n ON n.oid = c.connamespace WHERE n.nspname = 'hr' AND c.contype IN ('c', 'u', 'x') ORDER BY c.conname",
            connection);
        await using var rows = await query.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await rows.ReadAsync(TestContext.Current.CancellationToken))
            actual.Add(rows.GetString(0));

        var mapped = Catalogue.Constraints.Where(name => name.StartsWith("hr.", StringComparison.Ordinal)).ToArray();
        var exempt = Catalogue.Unmapped.Where(name => name.StartsWith("hr.", StringComparison.Ordinal)).ToArray();
        Assert.Equal(new[] { "hr.position_position_code_key", "hr.salary_monthly_salary_check" }, exempt.Order());
        Assert.Equal(actual.Order(), mapped.Concat(exempt).Order());
    }
}
