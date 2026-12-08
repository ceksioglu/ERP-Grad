namespace Erp.Shared.Users;

/// <summary>Claim types in the access token. They keep their JWT names: nothing renames them on the way in.</summary>
public static class ErpClaims
{
    /// <summary>The account's id (auth.user.id).</summary>
    public const string UserId = "sub";

    /// <summary>The account's username.</summary>
    public const string UserName = "name";

    /// <summary>One claim per role.</summary>
    public const string Role = "role";

    /// <summary>The signed-in user's core.employee id.</summary>
    public const string EmployeeId = "employee_id";

    /// <summary>The account's security stamp when the token was issued. A token whose stamp is out of date is refused.</summary>
    public const string SecurityStamp = "stamp";
}
