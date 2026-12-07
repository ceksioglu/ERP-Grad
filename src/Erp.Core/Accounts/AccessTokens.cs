using Erp.Shared.Users;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Erp.Core.Accounts;

/// <summary>What a successful login returns. Send the token as "Authorization: Bearer &lt;accessToken&gt;".</summary>
/// <param name="AccessToken">A signed JWT carrying the account, its employee and its roles.</param>
/// <param name="TokenType">Always "Bearer".</param>
/// <param name="ExpiresAt">When the token stops working; sign in again after that.</param>
public sealed record LoginResponse(string AccessToken, string TokenType, DateTimeOffset ExpiresAt);

/// <summary>Issues access tokens (HS256 JWTs) for signed-in accounts.</summary>
public sealed class AccessTokens(IOptions<JwtOptions> options, TimeProvider time)
{
    private static readonly JsonWebTokenHandler Handler = new();

    public LoginResponse Create(AppUser user, IEnumerable<string> roles)
    {
        var settings = options.Value;
        var now = time.GetUtcNow();
        var expires = now + settings.Lifetime;
        var token = Handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = settings.Issuer,
            Audience = settings.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            Claims = new Dictionary<string, object>
            {
                [ErpClaims.UserId] = user.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                [ErpClaims.UserName] = user.UserName!,
                [ErpClaims.EmployeeId] = user.EmployeeId,
                [ErpClaims.Role] = roles.ToArray(),
                [ErpClaims.SecurityStamp] = user.SecurityStamp!,
            },
            SigningCredentials = new SigningCredentials(settings.Key(), SecurityAlgorithms.HmacSha256),
        });
        return new LoginResponse(token, "Bearer", expires);
    }
}
