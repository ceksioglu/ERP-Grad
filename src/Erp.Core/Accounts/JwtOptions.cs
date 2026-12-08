using Microsoft.IdentityModel.Tokens;

namespace Erp.Core.Accounts;

/// <summary>Access token settings, from the "Jwt" configuration section.</summary>
public sealed class JwtOptions
{
    public const string Section = "Jwt";

    public string Issuer { get; set; } = "erp-grad";

    public string Audience { get; set; } = "erp-grad-api";

    /// <summary>
    /// At least 32 random bytes, base64-encoded. Never committed: in Development scripts/dev-secrets.sh stores one
    /// in dotnet user-secrets; elsewhere set the Jwt__SigningKey environment variable.
    /// </summary>
    public string? SigningKey { get; set; }

    /// <summary>How long a token works. There are no refresh tokens: after this, sign in again.</summary>
    public TimeSpan Lifetime { get; set; } = TimeSpan.FromHours(8);

    internal const string KeyProblem =
        "Jwt:SigningKey must be at least 32 random bytes, base64-encoded. In Development run scripts/dev-secrets.sh; elsewhere set the Jwt__SigningKey environment variable.";

    internal bool HasUsableKey()
    {
        try
        {
            return SigningKey is not null && Convert.FromBase64String(SigningKey).Length >= 32;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    internal SymmetricSecurityKey Key() => new(Convert.FromBase64String(SigningKey!));
}
