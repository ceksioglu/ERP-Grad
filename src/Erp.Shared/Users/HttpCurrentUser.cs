using System.Globalization;
using System.Security.Claims;
using Erp.Shared.Errors;
using Microsoft.AspNetCore.Http;

namespace Erp.Shared.Users;

/// <summary>Reads the caller from the request's authenticated user (the access token's claims).</summary>
internal sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal? User => accessor.HttpContext?.User;

    public bool IsAuthenticated => User?.Identity?.IsAuthenticated == true;

    public int UserId => Number(ErpClaims.UserId);

    public int EmployeeId => Number(ErpClaims.EmployeeId);

    public IReadOnlyList<string> Roles =>
        IsAuthenticated ? [.. User!.FindAll(ErpClaims.Role).Select(claim => claim.Value)] : [];

    public bool IsInRole(string role) => User?.IsInRole(role) == true;

    private int Number(string claim) =>
        IsAuthenticated && int.TryParse(User!.FindFirst(claim)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new ErpException(SharedErrors.Unauthorized);
}
