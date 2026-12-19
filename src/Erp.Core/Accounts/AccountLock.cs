using Microsoft.AspNetCore.Identity;

namespace Erp.Core.Accounts;

internal static class AccountLock
{
    /// <summary>
    /// lockout_end of an account that stays locked until an Admin unlocks it: an Admin locked it, or its employee
    /// was rehired (CORE-10). A wrong-password lockout ends after a few minutes instead. Exactly representable in
    /// PostgreSQL, unlike DateTimeOffset.MaxValue.
    /// </summary>
    public static readonly DateTimeOffset Indefinite = new(9999, 12, 31, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Locks the account until an Admin unlocks it, and ends its access tokens. Lock its row first
    /// (<c>AccountRows.LockAccountAsync</c>). Taking a usable Admin away needs the CORE-9 check before this.
    /// </summary>
    public static async Task LockUntilUnlockedAsync(this UserManager<AppUser> users, AppUser user)
    {
        (await users.SetLockoutEnabledAsync(user, true)).ThrowIfFailed();
        (await users.SetLockoutEndDateAsync(user, Indefinite)).ThrowIfFailed();
        (await users.UpdateSecurityStampAsync(user)).ThrowIfFailed();
    }
}
