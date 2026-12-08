using Erp.Core.Accounts;
using Erp.Core.Errors;
using Erp.Shared.Commands;
using Erp.Shared.Errors;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Identity;

namespace Erp.Core.Features.Users;

/// <summary>
/// An Admin locks an account until it's unlocked. Its tokens stop working at once. The last usable Admin can't be
/// locked (CORE-9).
/// </summary>
public sealed record LockUser(int UserId) : ICommand<UserDetails>;

internal sealed class LockUserHandler(
    AuthDbContext auth, UserManager<AppUser> users, UserQueries queries, ICurrentUser caller, LastAdminGuard lastAdmin)
    : ICommandHandler<LockUser, UserDetails>
{
    public async Task<UserDetails> HandleAsync(LockUser command, CancellationToken cancellationToken)
    {
        if (command.UserId == caller.UserId)
        {
            throw new ErpException(CoreErrors.CannotLockOwnAccount);
        }
        await lastAdmin.EnsureNotLastAdminAsync(command.UserId, cancellationToken);
        var user = await auth.LockAccountAsync(command.UserId, cancellationToken);
        (await users.SetLockoutEnabledAsync(user, true)).ThrowIfFailed();
        (await users.SetLockoutEndDateAsync(user, AccountLock.Indefinite)).ThrowIfFailed();
        (await users.UpdateSecurityStampAsync(user)).ThrowIfFailed();
        return await queries.GetAsync(user.Id, cancellationToken);
    }
}

/// <summary>An Admin unlocks an account, whether an Admin locked it or too many wrong passwords did.</summary>
public sealed record UnlockUser(int UserId) : ICommand<UserDetails>;

internal sealed class UnlockUserHandler(AuthDbContext auth, UserManager<AppUser> users, UserQueries queries)
    : ICommandHandler<UnlockUser, UserDetails>
{
    public async Task<UserDetails> HandleAsync(UnlockUser command, CancellationToken cancellationToken)
    {
        var user = await auth.LockAccountAsync(command.UserId, cancellationToken);
        (await users.SetLockoutEndDateAsync(user, null)).ThrowIfFailed();
        (await users.ResetAccessFailedCountAsync(user)).ThrowIfFailed();
        return await queries.GetAsync(user.Id, cancellationToken);
    }
}
