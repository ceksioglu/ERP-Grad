using System.Globalization;
using Erp.Shared.Errors;
using Microsoft.AspNetCore.Http;

namespace Erp.Shared.Users;

/// <summary>Reads the caller from the request's authenticated user (the access token's claims).</summary>
internal sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private System.Security.Claims.ClaimsPrincipal? User => accessor.HttpContext?.User;

    public bool IsAuthenticated => User?.Identity?.IsAuthenticated == true;

    public int EmployeeId =>
        IsAuthenticated && int.TryParse(User!.FindFirst(ErpClaims.EmployeeId)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? id
            : throw new ErpException(SharedErrors.Unauthorized);

    public bool IsInRole(string role) => User?.IsInRole(role) == true;
}
