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

    /// <summary>
    /// Which of these employees are active today. Locks nothing: use it where something else makes commands take
    /// turns, such as the Admin role's lock in the last-Admin check.
    /// </summary>
    Task<IReadOnlySet<int>> ActiveAmongAsync(IReadOnlyCollection<int> employeeIds, CancellationToken cancellationToken);
}

internal sealed class EmployeeStatus(IUnitOfWork unit, TimeProvider time) : IEmployeeStatus
{
    // The one definition of an active employee. $1 is an array of employee ids, $2 is today.
    private const string Active = """
        SELECT e.employee_id
        FROM core.employee e
        JOIN hr.employment j ON j.employee_id = e.employee_id
        WHERE e.employee_id = ANY ($1) AND e.is_active AND j.status = 'ACTIVE' AND j.hired_on <= $2
        """;

    public async Task<bool> IsActiveAsync(int employeeId, CancellationToken cancellationToken) =>
        (await QueryAsync([employeeId], lockRows: unit.Transaction is not null, cancellationToken)).Count > 0;

    public Task<IReadOnlySet<int>> ActiveAmongAsync(IReadOnlyCollection<int> employeeIds, CancellationToken cancellationToken) =>
        QueryAsync(employeeIds, lockRows: false, cancellationToken);

    private async Task<IReadOnlySet<int>> QueryAsync(IReadOnlyCollection<int> employeeIds, bool lockRows, CancellationToken cancellationToken)
    {
        if (employeeIds.Count == 0)
        {
            return new HashSet<int>();
        }
        if (unit.Connection.State != ConnectionState.Open)
        {
            await unit.Connection.OpenAsync(cancellationToken);
        }
        await using var command = new NpgsqlCommand(lockRows ? Active + " FOR SHARE" : Active, unit.Connection, unit.Transaction);
        command.Parameters.Add(new NpgsqlParameter { Value = employeeIds.ToArray() });
        command.Parameters.Add(new NpgsqlParameter { Value = DateOnly.FromDateTime(time.GetLocalNow().DateTime) });
        var active = new HashSet<int>();
        await using var rows = await command.ExecuteReaderAsync(cancellationToken);
        while (await rows.ReadAsync(cancellationToken))
        {
            active.Add(rows.GetInt32(0));
        }
        return active;
    }
}
