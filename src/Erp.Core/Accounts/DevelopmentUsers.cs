using Erp.Core.Data;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Erp.Core.Accounts;

/// <summary>
/// Development only: one account per role, linked to a sample-data employee, so everyone can sign in from
/// Swagger right away. They all use the password in DevelopmentUsers:Password (scripts/dev-secrets.sh).
/// </summary>
public static class DevelopmentUsers
{
    public const string Section = "DevelopmentUsers";

    public sealed record Account(string UserName, string EmployeeNo, string Role);

    public static readonly IReadOnlyList<Account> All =
    [
        new("admin", "E-0001", ErpRoles.Admin),           // Mehmet Yılmaz, general manager
        new("sales", "E-0002", ErpRoles.Sales),           // Ayşe Demir, sales manager
        new("production", "E-0003", ErpRoles.Production), // Mustafa Çelik, production lead
        new("purchasing", "E-0004", ErpRoles.Purchasing), // Fatma Şahin, purchasing specialist
        new("hr", "E-0006", ErpRoles.HR),                 // Zeynep Kaya, accounting specialist
    ];

    /// <summary>The development account with this role.</summary>
    public static Account For(string role) => All.Single(account => account.Role == role);

    /// <summary>
    /// At startup, creates the development accounts that are missing and gives the others the configured password
    /// back. Call it only in Development.
    /// </summary>
    public static IServiceCollection AddDevelopmentUsers(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<DevelopmentUsersOptions>().Bind(configuration.GetSection(Section));
        services.AddHostedService<DevelopmentUserSeeder>();
        return services;
    }
}

public sealed class DevelopmentUsersOptions
{
    /// <summary>The development accounts' password. Kept in dotnet user-secrets, never committed.</summary>
    public string? Password { get; set; }
}

internal sealed class DevelopmentUserSeeder(
    IServiceScopeFactory scopes,
    IOptions<DevelopmentUsersOptions> options,
    ILogger<DevelopmentUserSeeder> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(options.Value.Password))
        {
            logger.LogWarning("No development users: DevelopmentUsers:Password isn't set. Run scripts/dev-secrets.sh, then restart the API.");
            return;
        }
        try
        {
            await SeedAsync(options.Value.Password, cancellationToken);
        }
        catch (Exception problem) when (problem is not OperationCanceledException)
        {
            // The API still starts, so Swagger and the health check can show what's wrong.
            logger.LogError(problem, "The development users couldn't be created. Is the database up, and has the migrator run with --seed?");
        }
    }

    private async Task SeedAsync(string password, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();

        foreach (var account in DevelopmentUsers.All)
        {
            var employeeId = await core.Employees
                .Where(employee => employee.EmployeeNo == account.EmployeeNo)
                .Select(employee => (int?)employee.EmployeeId)
                .SingleOrDefaultAsync(cancellationToken);
            if (employeeId is null)
            {
                logger.LogWarning("No development user {User}: employee {Employee} isn't in the database. Run the migrator with --seed.",
                    account.UserName, account.EmployeeNo);
                continue;
            }

            var user = await users.FindByNameAsync(account.UserName);
            if (user is null)
            {
                user = new AppUser { UserName = account.UserName, EmployeeId = employeeId.Value };
                (await users.CreateAsync(user, password)).ThrowIfFailed();
                (await users.AddToRoleAsync(user, account.Role)).ThrowIfFailed();
                logger.LogInformation("Created development user {User} ({Role}, employee {Employee}).", account.UserName, account.Role, account.EmployeeNo);
            }
            else
            {
                if (!await users.CheckPasswordAsync(user, password))
                {
                    (await users.ReplacePasswordAsync(user, password)).ThrowIfFailed();
                    logger.LogInformation("Development user {User} has the configured password again.", account.UserName);
                }
                if (!await users.IsInRoleAsync(user, account.Role)) // a startup that stopped between creating and adding the role
                {
                    (await users.AddToRoleAsync(user, account.Role)).ThrowIfFailed();
                    logger.LogInformation("Development user {User} has the {Role} role again.", account.UserName, account.Role);
                }
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
