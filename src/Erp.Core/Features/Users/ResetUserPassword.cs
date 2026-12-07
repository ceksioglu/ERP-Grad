using System.ComponentModel.DataAnnotations;
using Erp.Core.Accounts;
using Erp.Shared.Commands;
using Microsoft.AspNetCore.Identity;

namespace Erp.Core.Features.Users;

/// <param name="NewPassword">At least 8 characters, with an upper-case letter, a lower-case letter and a digit.</param>
public sealed record PasswordRequest([Required] string? NewPassword);

/// <summary>An Admin gives an account a new password. The account's tokens stop working.</summary>
public sealed record ResetUserPassword(int UserId, string NewPassword) : ICommand<Done>;

internal sealed class ResetUserPasswordHandler(AuthDbContext auth, UserManager<AppUser> users)
    : ICommandHandler<ResetUserPassword, Done>
{
    public async Task<Done> HandleAsync(ResetUserPassword command, CancellationToken cancellationToken)
    {
        var user = await auth.LockAccountAsync(command.UserId, cancellationToken);
        (await users.ReplacePasswordAsync(user, command.NewPassword)).ThrowIfFailed();
        return Done.Value;
    }
}
