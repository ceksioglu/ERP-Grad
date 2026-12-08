namespace Erp.Core.Accounts;

internal static class AccountLock
{
    /// <summary>
    /// lockout_end of an account an Admin locked: it stays locked until an Admin unlocks it. A wrong-password
    /// lockout ends after a few minutes instead. Exactly representable in PostgreSQL, unlike DateTimeOffset.MaxValue.
    /// </summary>
    public static readonly DateTimeOffset Indefinite = new(9999, 12, 31, 0, 0, 0, TimeSpan.Zero);
}
