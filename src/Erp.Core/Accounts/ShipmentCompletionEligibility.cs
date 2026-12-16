using Erp.Shared.Contracts.Core;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Core.Accounts;

internal sealed class ShipmentCompletionEligibility(
    AuthDbContext accounts, IEmployeeStatus employees, TimeProvider time) : IShipmentCompletionEligibility
{
    public async Task<bool> CanCompleteAsync(int employeeId, CancellationToken cancellationToken)
    {
        if (!await employees.IsActiveAsync(employeeId, cancellationToken))
            return false;

        var allowed = ErpPolicies.Roles[ErpPolicies.WriteSales];
        var now = time.GetUtcNow();
        return await (
            from account in accounts.Users
            join membership in accounts.UserRoles on account.Id equals membership.UserId
            join role in accounts.Roles on membership.RoleId equals role.Id
            where account.EmployeeId == employeeId && account.PasswordHash != null
                && (!account.LockoutEnabled || account.LockoutEnd == null || account.LockoutEnd <= now)
                && role.Name != null && allowed.Contains(role.Name)
            select account.Id).AnyAsync(cancellationToken);
    }
}
