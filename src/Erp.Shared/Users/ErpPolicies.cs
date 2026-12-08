using Microsoft.AspNetCore.Authorization;

namespace Erp.Shared.Users;

/// <summary>
/// Who may do what. Every endpoint needs a signed-in user unless it says [AllowAnonymous], so any signed-in user
/// can read every cycle (cycles depend on each other). Writing actions name a policy:
/// <c>[Authorize(Policy = ErpPolicies.WriteManufacturing)]</c>.
/// </summary>
public static class ErpPolicies
{
    /// <summary>Accounts, shared master data (items, customers, suppliers) and stock corrections.</summary>
    public const string Admin = "Admin";

    public const string WriteSales = "Write.Sales";
    public const string WritePurchasing = "Write.Purchasing";
    public const string WriteManufacturing = "Write.Manufacturing";
    public const string WriteHR = "Write.HR";

    /// <summary>Stock counts, transfers between locations and their reversals: the people who run the warehouse.</summary>
    public const string WriteInventory = "Write.Inventory";

    /// <summary>CORE-8: only HR and Admin read salaries.</summary>
    public const string ReadSalaries = "Read.Salaries";

    /// <summary>The roles each policy lets in. Admin is in every one.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Roles = new Dictionary<string, string[]>
    {
        [Admin] = [ErpRoles.Admin],
        [WriteSales] = [ErpRoles.Sales, ErpRoles.Admin],
        [WritePurchasing] = [ErpRoles.Purchasing, ErpRoles.Admin],
        [WriteManufacturing] = [ErpRoles.Production, ErpRoles.Admin],
        [WriteHR] = [ErpRoles.HR, ErpRoles.Admin],
        [WriteInventory] = [ErpRoles.Production, ErpRoles.Purchasing, ErpRoles.Admin],
        [ReadSalaries] = [ErpRoles.HR, ErpRoles.Admin],
    };

    /// <summary>Called once, by the API host: <c>services.AddAuthorization(ErpPolicies.Configure)</c>.</summary>
    public static void Configure(AuthorizationOptions options)
    {
        options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
        foreach (var (policy, roles) in Roles)
        {
            options.AddPolicy(policy, builder => builder.RequireRole(roles));
        }
    }
}
