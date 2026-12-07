using System.ComponentModel.DataAnnotations;
using Erp.Core.Accounts;
using Erp.Core.Features.Users;
using Erp.Shared.Commands;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Identity;

namespace Erp.Core.Features.Auth;

/// <param name="CurrentPassword">The password the account has now.</param>
/// <param name="NewPassword">At least 8 characters, with an upper-case letter, a lower-case letter and a digit.</param>
public sealed record ChangePasswordRequest([Required] string? CurrentPassword, [Required] string? NewPassword)
{
    public ChangeOwnPassword ToCommand() => new(CurrentPassword!, NewPassword!);
}

/// <summary>The caller changes their own password. Their tokens, this one included, stop working: sign in again.</summary>
public sealed record ChangeOwnPassword(string CurrentPassword, string NewPassword) : ICommand<Done>;

internal sealed class ChangeOwnPasswordHandler(AuthDbContext auth, UserManager<AppUser> users, ICurrentUser caller)
    : ICommandHandler<ChangeOwnPassword, Done>
{
    public async Task<Done> HandleAsync(ChangeOwnPassword command, CancellationToken cancellationToken)
    {
        var user = await auth.LockAccountAsync(caller.UserId, cancellationToken);
        (await users.ChangePasswordAsync(user, command.CurrentPassword, command.NewPassword)).ThrowIfFailed();
        return Done.Value;
    }
}
