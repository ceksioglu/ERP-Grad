using System.Data;
using Erp.Shared.Data;
using Npgsql;

namespace Erp.Shared.Users;

/// <summary>
/// CORE-2 and HR-9: only an active employee signs in or records anything. Active means core.employee.is_active,
/// and an hr.employment with status ACTIVE that has started by today; on leave, suspended and former employees
/// are not. The command runner checks the caller before every command, and login checks before issuing a token.
/// </summary>
public interface IEmployeeStatus
{
    /// <summary>
    /// Whether the employee is active today. Inside a command it also locks the employee's rows until the
    /// command ends, so HR can't make the employee inactive halfway through it.
    /// </summary>
    Task<bool> IsActiveAsync(int employeeId, CancellationToken cancellationToken);
}

internal sealed class EmployeeStatus(IUnitOfWork unit, TimeProvider time) : IEmployeeStatus
{
    public async Task<bool> IsActiveAsync(int employeeId, CancellationToken cancellationToken)
    {
        if (unit.Connection.State != ConnectionState.Open)
        {
            await unit.Connection.OpenAsync(cancellationToken);
        }
        var sql = """
            SELECT 1
            FROM core.employee e
            JOIN hr.employment j ON j.employee_id = e.employee_id
            WHERE e.employee_id = $1 AND e.is_active AND j.status = 'ACTIVE' AND j.hired_on <= $2
            """;
        await using var command = new NpgsqlCommand(unit.Transaction is null ? sql : sql + " FOR SHARE", unit.Connection, unit.Transaction);
        command.Parameters.Add(new NpgsqlParameter { Value = employeeId });
        command.Parameters.Add(new NpgsqlParameter { Value = DateOnly.FromDateTime(time.GetLocalNow().DateTime) });
        return await command.ExecuteScalarAsync(cancellationToken) is not null;
    }
}
