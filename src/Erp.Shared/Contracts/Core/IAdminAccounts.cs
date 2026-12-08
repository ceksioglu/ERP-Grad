namespace Erp.Shared.Contracts.Core;

/// <summary>Accounts, as other modules need them. Owner: ceksioglu (Core). Used by HR.</summary>
public interface IAdminAccounts
{
    /// <summary>
    /// 409 last_admin if this employee's account is the last Admin who can sign in (CORE-9). Call it in the command
    /// that makes the employee inactive (core.employee.is_active, or an hr.employment status other than ACTIVE),
    /// before that change. It locks the employee's row and then the Admin role until the command ends, so a change
    /// to another Admin made at the same moment waits and sees this one. Does nothing for an employee without an
    /// account, or one who isn't a usable Admin.
    /// </summary>
    Task EnsureEmployeeCanLeaveAsync(int employeeId, CancellationToken cancellationToken);
}
