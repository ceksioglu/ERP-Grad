using System.ComponentModel.DataAnnotations;
using Erp.Core.Accounts;
using Erp.Core.Errors;
using Erp.Core.Features.Users;
using Erp.Shared.Commands;
using Erp.Shared.Errors;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Erp.Core.Features.Auth;

/// <param name="CurrentPassword">The password the account has now.</param>
/// <param name="NewPassword">At least 8 characters, with an upper-case letter, a lower-case letter and a digit.</param>
public sealed record ChangePasswordRequest([Required] string? CurrentPassword, [Required] string? NewPassword)
{
    public ChangeOwnPassword ToCommand() => new(CurrentPassword!, NewPassword!);
}

/// <summary>The caller changes their own password. Their tokens, this one included, stop working: sign in again.</summary>
public sealed record ChangeOwnPassword(string CurrentPassword, string NewPassword) : ICommand<Done>;

internal sealed class ChangeOwnPasswordHandler(AuthDbContext auth, UserManager<AppUser> users, ICurrentUser caller, FailedSignIns failures)
    : ICommandHandler<ChangeOwnPassword, Done>
{
    public async Task<Done> HandleAsync(ChangeOwnPassword command, CancellationToken cancellationToken)
    {
        // Wrong current passwords count like wrong logins, so a stolen token can't be used to guess the password.
        // Checked before the account row is locked: FailedSignIns updates that row on a connection of its own.
        var current = await auth.Users.AsNoTracking().SingleAsync(user => user.Id == caller.UserId, cancellationToken);
        if (await users.IsLockedOutAsync(current))
        {
            throw new ErpException(CoreErrors.AccountLocked);
        }
        if (!FailedSignIns.IsRight(users, current, command.CurrentPassword))
        {
            await failures.RecordAsync(current.Id, cancellationToken);
            throw new ErpException(CoreErrors.CurrentPasswordWrong);
        }
        var user = await auth.LockAccountAsync(caller.UserId, cancellationToken);
        (await users.ChangePasswordAsync(user, command.CurrentPassword, command.NewPassword)).ThrowIfFailed();
        return Done.Value;
    }
}
