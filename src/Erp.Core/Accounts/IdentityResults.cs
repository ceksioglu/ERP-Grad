using Erp.Core.Errors;
using Erp.Shared.Errors;
using Microsoft.AspNetCore.Identity;

namespace Erp.Core.Accounts;

internal static class IdentityResults
{
    /// <summary>Turns a failed Identity result into the matching business error. Anything unexpected is a bug (500).</summary>
    public static void ThrowIfFailed(this IdentityResult result)
    {
        if (result.Succeeded)
        {
            return;
        }
        var codes = result.Errors.Select(error => error.Code).ToHashSet();
        throw codes switch
        {
            _ when codes.Contains(nameof(IdentityErrorDescriber.PasswordMismatch)) => new ErpException(CoreErrors.CurrentPasswordWrong),
            _ when codes.Contains(nameof(IdentityErrorDescriber.DuplicateUserName)) => new ErpException(CoreErrors.UsernameTaken),
            _ when codes.Contains(nameof(IdentityErrorDescriber.InvalidUserName)) => new ErpException(CoreErrors.InvalidUsername),
            _ when codes.Any(code => code.StartsWith("Password", StringComparison.Ordinal)) => new ErpException(CoreErrors.PasswordTooWeak),
            _ => (Exception)new InvalidOperationException(
                $"Identity refused the change: {string.Join("; ", result.Errors.Select(error => $"{error.Code}: {error.Description}"))}"),
        };
    }

    /// <summary>
    /// Gives the account a new password without knowing the old one (an Admin's reset, the development users).
    /// Checks the password rules, then saves the new hash with a new security stamp, in one update, so the
    /// account's earlier tokens stop working.
    /// </summary>
    public static async Task<IdentityResult> ReplacePasswordAsync(this UserManager<AppUser> users, AppUser user, string password)
    {
        foreach (var validator in users.PasswordValidators)
        {
            var check = await validator.ValidateAsync(users, user, password);
            if (!check.Succeeded)
            {
                return check;
            }
        }
        user.PasswordHash = users.PasswordHasher.HashPassword(user, password);
        return await users.UpdateSecurityStampAsync(user);
    }
}
