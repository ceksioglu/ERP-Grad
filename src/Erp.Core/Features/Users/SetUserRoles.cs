using System.ComponentModel.DataAnnotations;
using Erp.Core.Accounts;
using Erp.Core.Errors;
using Erp.Shared.Commands;
using Erp.Shared.Errors;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Identity;

namespace Erp.Core.Features.Users;

/// <param name="Roles">The account's roles from now on: any of Admin, Sales, Purchasing, Production and HR.</param>
public sealed record RolesRequest([Required] IReadOnlyList<string>? Roles);

/// <summary>An Admin replaces an account's roles. If they change, the account's tokens stop working: it signs in again.</summary>
public sealed record SetUserRoles(int UserId, IReadOnlyList<string> Roles) : ICommand<UserDetails>;

internal sealed class SetUserRolesHandler(AuthDbContext auth, UserManager<AppUser> users, UserQueries queries, ICurrentUser caller)
    : ICommandHandler<SetUserRoles, UserDetails>
{
    public async Task<UserDetails> HandleAsync(SetUserRoles command, CancellationToken cancellationToken)
    {
        var roles = AccountRows.RoleNames(command.Roles);
        var user = await auth.LockAccountAsync(command.UserId, cancellationToken);
        if (user.Id == caller.UserId && !roles.Contains(ErpRoles.Admin))
        {
            throw new ErpException(CoreErrors.CannotRemoveOwnAdminRole);
        }

        var current = await users.GetRolesAsync(user);
        var removed = current.Except(roles).ToList();
        var added = roles.Except(current).ToList();
        if (removed.Count + added.Count > 0)
        {
            (await users.RemoveFromRolesAsync(user, removed)).ThrowIfFailed();
            (await users.AddToRolesAsync(user, added)).ThrowIfFailed();
            (await users.UpdateSecurityStampAsync(user)).ThrowIfFailed(); // tokens with the old roles stop working
        }
        return await queries.GetAsync(user.Id, cancellationToken);
    }
}
