using Erp.Core.Data;
using Erp.Shared.Contracts.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Core.Accounts;

/// <summary>The real <see cref="IAdminAccounts"/>, for HR.</summary>
internal sealed class AdminAccounts(CoreDbContext core, AuthDbContext auth, LastAdminGuard lastAdmin) : IAdminAccounts
{
    public async Task EnsureEmployeeCanLeaveAsync(int employeeId, CancellationToken cancellationToken)
    {
        // The employee's row before the Admin role: a command the employee is running holds that row
        // (IEmployeeStatus) and may be waiting for the role, so taking the role first could deadlock.
        await core.Database.ExecuteSqlAsync($"SELECT 1 FROM core.employee WHERE employee_id = {employeeId} FOR NO KEY UPDATE", cancellationToken);
        var userId = await auth.Users
            .Where(user => user.EmployeeId == employeeId)
            .Select(user => (int?)user.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (userId is { } id)
        {
            await lastAdmin.EnsureNotLastAdminAsync(id, cancellationToken);
        }
    }
}
