namespace Erp.Shared.Users;

/// <summary>
/// Who is calling. Handlers fill created_by, recorded_by and the like from <see cref="EmployeeId"/>,
/// never from the request body.
/// </summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }

    /// <summary>The caller's account (auth.user.id). Throws ErpException (401 unauthorized) when nobody is signed in.</summary>
    int UserId { get; }

    /// <summary>The caller's employee. Throws ErpException (401 unauthorized) when nobody is signed in.</summary>
    int EmployeeId { get; }

    /// <summary>The caller's roles (ErpRoles); empty when nobody is signed in.</summary>
    IReadOnlyList<string> Roles { get; }

    bool IsInRole(string role);
}
