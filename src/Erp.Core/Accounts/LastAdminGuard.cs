using Erp.Core.Errors;
using Erp.Shared.Errors;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Core.Accounts;

/// <summary>
/// CORE-9: at least one Admin can always sign in. A usable Admin has the Admin role, isn't locked by an Admin, and
/// belongs to an active employee (IEmployeeStatus). A lockout after wrong passwords ends by itself, so it still counts.
/// Every command that can take an Admin away calls this before it writes.
/// </summary>
internal sealed class LastAdminGuard(AuthDbContext auth, IEmployeeStatus employees)
{
    /// <summary>
    /// 409 last_admin if this account is a usable Admin and no other is. First it locks the Admin role's row until
    /// the command ends, so these commands take turns and the second sees what the first did, even when two Admins
    /// lock each other at the same moment. Call it before locking the account's row, so the locks are always taken
    /// in the same order. It reads the Admins' employees without locking them: their commands hold those rows
    /// (IEmployeeStatus) while they wait for the Admin role, so waiting for the rows here could deadlock.
    /// </summary>
    public async Task EnsureNotLastAdminAsync(int userId, CancellationToken cancellationToken)
    {
        await auth.Database.ExecuteSqlAsync($"SELECT 1 FROM auth.role WHERE name = {ErpRoles.Admin} FOR UPDATE", cancellationToken);
        var admins = await (
                from userRole in auth.UserRoles
                join role in auth.Roles on userRole.RoleId equals role.Id
                join user in auth.Users on userRole.UserId equals user.Id
                where role.Name == ErpRoles.Admin && (user.LockoutEnd == null || user.LockoutEnd < AccountLock.Indefinite)
                select new { user.Id, user.EmployeeId })
            .ToListAsync(cancellationToken);
        var active = await employees.ActiveAmongAsync([.. admins.Select(admin => admin.EmployeeId)], cancellationToken);
        var usable = admins.Where(admin => active.Contains(admin.EmployeeId)).Select(admin => admin.Id).ToList();

        // An account that isn't a usable Admin now takes none away.
        if (usable.Contains(userId) && usable.Count == 1)
        {
            throw new ErpException(CoreErrors.LastAdmin);
        }
    }
}
