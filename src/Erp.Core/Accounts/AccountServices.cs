using Erp.Core.Features.Auth;
using Erp.Shared.Contracts.Core;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Erp.Core.Accounts;

internal static class AccountServices
{
    /// <summary>Identity over auth.*, JWT sign-in, the last-Admin check and IAdminAccounts.</summary>
    public static IServiceCollection AddAccounts(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.Section))
            .Validate(options => options.HasUsableKey(), JwtOptions.KeyProblem)
            .ValidateOnStart();

        services.AddIdentityCore<AppUser>(options =>
            {
                options.Password.RequiredLength = 8; // the rules are spelled out in the password_too_weak message
                options.Password.RequireUppercase = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireDigit = true;
                options.Password.RequireNonAlphanumeric = false;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
                options.Lockout.AllowedForNewUsers = true;
            })
            .AddRoles<IdentityRole<int>>()
            .AddEntityFrameworkStores<AuthDbContext>()
            .AddSignInManager();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((bearer, jwt) =>
            {
                bearer.MapInboundClaims = false; // keep the token's claim names: sub, name, role, employee_id
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = jwt.Value.Issuer,
                    ValidAudience = jwt.Value.Audience,
                    IssuerSigningKey = jwt.Value.HasUsableKey() ? jwt.Value.Key() : null,
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    NameClaimType = ErpClaims.UserName,
                    RoleClaimType = ErpClaims.Role,
                    ClockSkew = TimeSpan.FromSeconds(30),
                };
                bearer.Events = new JwtBearerEvents { OnTokenValidated = RefuseOutdatedTokensAsync };
            });

        services.AddScoped<AccessTokens>();
        services.AddScoped<LoginHandler>();
        services.AddScoped<LastAdminGuard>();
        services.AddSingleton<FailedSignIns>();
        services.AddScoped<IAdminAccounts, AdminAccounts>();
        return services;
    }

    /// <summary>
    /// Changing an account's password or roles, locking it, or making its employee inactive gives it a new security
    /// stamp. A token issued before that carries the old stamp and stops working at once, instead of when it expires.
    /// </summary>
    private static async Task RefuseOutdatedTokensAsync(TokenValidatedContext context)
    {
        var principal = context.Principal!;
        if (!int.TryParse(principal.FindFirst(ErpClaims.UserId)?.Value, out var userId))
        {
            context.Fail("The token has no account.");
            return;
        }
        var stamp = await context.HttpContext.RequestServices.GetRequiredService<AuthDbContext>().Users
            .Where(user => user.Id == userId)
            .Select(user => user.SecurityStamp)
            .SingleOrDefaultAsync(context.HttpContext.RequestAborted);
        if (stamp is null || stamp != principal.FindFirst(ErpClaims.SecurityStamp)?.Value)
        {
            context.Fail("The account changed after this token was issued: sign in again.");
        }
    }
}
