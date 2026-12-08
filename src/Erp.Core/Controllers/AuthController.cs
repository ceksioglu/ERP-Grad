using Erp.Core.Accounts;
using Erp.Core.Features.Auth;
using Erp.Core.Features.Users;
using Erp.Shared.Commands;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Core.Controllers;

/// <summary>Signing in, and the signed-in user's own account.</summary>
[ApiController]
[Route("api/auth")]
[Tags("Auth")]
public sealed class AuthController(ICommandRunner commands, ICurrentUser caller) : ControllerBase
{
    /// <summary>
    /// Signs in and returns an access token, valid for 8 hours. Send it as "Authorization: Bearer &lt;accessToken&gt;";
    /// in Swagger, click Authorize and paste it. 401 invalid_credentials for a wrong username or password,
    /// 403 account_locked after five wrong passwords (for five minutes) or when an Admin locked the account,
    /// 403 employee_not_active when the account's employee is inactive, on leave or gone.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("login")]
    [NoIdempotencyKey]
    public Task<LoginResponse> Login(LoginRequest body, [FromServices] LoginHandler login, CancellationToken cancellationToken) =>
        login.HandleAsync(body, cancellationToken);

    /// <summary>The signed-in account: its employee and roles.</summary>
    [HttpGet("me")]
    public Task<UserDetails> Me([FromServices] UserQueries users, CancellationToken cancellationToken) =>
        users.GetAsync(caller.UserId, cancellationToken);

    /// <summary>
    /// Changes the signed-in account's password. Every token of the account stops working, this one too:
    /// sign in again. 400 current_password_wrong or password_too_weak.
    /// </summary>
    [Authorize]
    [HttpPost("password")]
    [NoIdempotencyKey]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest body, CancellationToken cancellationToken)
    {
        await commands.ExecuteAsync(body.ToCommand(), cancellationToken);
        return NoContent();
    }
}
