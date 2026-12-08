using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Erp.Core.Accounts;

/// <summary>
/// Counts wrong passwords, for login and for changing one's own password. Each count is one atomic update on a
/// connection of its own, so every attempt counts even when many arrive at once, and a count made in a command
/// stays even though the command rolls back. Identity's own counter reads, adds and saves, so parallel attempts
/// overwrite each other. Don't call it while the command holds a lock on the account row: it would wait for itself.
/// </summary>
public sealed class FailedSignIns(NpgsqlDataSource database, IOptions<IdentityOptions> identity, TimeProvider time)
{
    /// <summary>Counts one wrong password. At the limit (5) it locks the account for the lockout time (5 minutes) and starts counting again.</summary>
    public async Task RecordAsync(int userId, CancellationToken cancellationToken)
    {
        var lockout = identity.Value.Lockout;
        await using var command = database.CreateCommand(
            """
            UPDATE auth."user" SET
                access_failed_count = CASE WHEN access_failed_count + 1 >= $2 THEN 0 ELSE access_failed_count + 1 END,
                lockout_end = CASE WHEN access_failed_count + 1 >= $2 THEN $3 ELSE lockout_end END
            WHERE id = $1 AND lockout_enabled
            """);
        command.Parameters.Add(new NpgsqlParameter { Value = userId });
        command.Parameters.Add(new NpgsqlParameter { Value = lockout.MaxFailedAccessAttempts });
        command.Parameters.Add(new NpgsqlParameter { Value = time.GetUtcNow() + lockout.DefaultLockoutTimeSpan });
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Starts counting again after the right password.</summary>
    public async Task ResetAsync(int userId, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand("""UPDATE auth."user" SET access_failed_count = 0 WHERE id = $1 AND access_failed_count <> 0""");
        command.Parameters.Add(new NpgsqlParameter { Value = userId });
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Whether the password is right, without the side effects of UserManager.CheckPasswordAsync (it may save a new hash).</summary>
    public static bool IsRight(UserManager<AppUser> users, AppUser user, string password) =>
        user.PasswordHash is { } hash && users.PasswordHasher.VerifyHashedPassword(user, hash, password) != PasswordVerificationResult.Failed;
}
