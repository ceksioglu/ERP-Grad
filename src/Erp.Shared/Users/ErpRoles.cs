namespace Erp.Shared.Users;

/// <summary>The roles an account can have: one per cycle, plus Admin. They're rows in auth.role (database/schema/08-auth.sql).</summary>
public static class ErpRoles
{
    /// <summary>Everything: every cycle's writes, master data, stock corrections and accounts.</summary>
    public const string Admin = "Admin";

    /// <summary>Order to Cash.</summary>
    public const string Sales = "Sales";

    /// <summary>Purchase to Pay.</summary>
    public const string Purchasing = "Purchasing";

    /// <summary>Plan to Manufacture.</summary>
    public const string Production = "Production";

    /// <summary>Hire to Retire, and salaries.</summary>
    public const string HR = "HR";

    public static readonly IReadOnlyList<string> All = [Admin, Sales, Purchasing, Production, HR];
}
