using Erp.Core.Accounts;
using Erp.Core.Errors;
using Erp.Shared.Errors;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Core.Features.Users;

internal static class AccountRows
{
    /// <summary>
    /// Loads an account for changing, and locks its row until the command ends (backend-rules.md rule 2: lock,
    /// then check, then write), so two Admins changing the same account take turns. 404 user_not_found if missing.
    /// </summary>
    public static async Task<AppUser> LockAccountAsync(this AuthDbContext auth, int userId, CancellationToken cancellationToken) =>
        (await auth.Users.FromSql($"SELECT * FROM auth.user WHERE id = {userId} FOR UPDATE").ToListAsync(cancellationToken)).SingleOrDefault()
        ?? throw new ErpException(CoreErrors.UserNotFound, userId);

    /// <summary>The roles as ErpRoles spells them, without repeats. 400 unknown_role for a name that isn't a role.</summary>
    public static IReadOnlyList<string> RoleNames(IEnumerable<string> names) =>
    [
        .. names.Select(name => ErpRoles.All.FirstOrDefault(role => string.Equals(role, name, StringComparison.OrdinalIgnoreCase))
                                ?? throw new ErpException(CoreErrors.UnknownRole, name))
            .Distinct(),
    ];
}
