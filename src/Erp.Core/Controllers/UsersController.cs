using Erp.Core.Features.Users;
using Erp.Shared.Commands;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Core.Controllers;

/// <summary>Accounts, for Admins: who can sign in, as which employee, with which roles.</summary>
[ApiController]
[Route("api/users")]
[Tags("Users")]
[Authorize(Policy = ErpPolicies.Admin)]
public sealed class UsersController(ICommandRunner commands, UserQueries users) : ControllerBase
{
    /// <summary>Every account, by username.</summary>
    [HttpGet]
    public Task<Paged<UserDetails>> List([FromQuery] PageRequest paging, CancellationToken cancellationToken) =>
        users.ListAsync(paging, cancellationToken);

    /// <summary>One account. 404 user_not_found.</summary>
    [HttpGet("{id:int}")]
    public Task<UserDetails> Get(int id, CancellationToken cancellationToken) => users.GetAsync(id, cancellationToken);

    /// <summary>
    /// Creates an account for an employee. 400 unknown_employee, unknown_role, invalid_username or password_too_weak;
    /// 409 username_taken or employee_has_account.
    /// </summary>
    [HttpPost]
    [NoIdempotencyKey]
    [ProducesResponseType(StatusCodes.Status201Created)]
    public async Task<ActionResult<UserDetails>> Create(NewUser body, CancellationToken cancellationToken)
    {
        var user = await commands.ExecuteAsync(body.ToCommand(), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = user.UserId }, user);
    }

    /// <summary>
    /// Replaces the account's roles. If they change, its tokens stop working and it signs in again.
    /// 409 cannot_remove_own_admin_role; 409 last_admin if no other Admin could sign in afterwards.
    /// </summary>
    [HttpPut("{id:int}/roles")]
    public Task<UserDetails> SetRoles(int id, RolesRequest body, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new SetUserRoles(id, body.Roles!), cancellationToken);

    /// <summary>Gives the account a new password. Its tokens stop working. 400 password_too_weak.</summary>
    [HttpPost("{id:int}/reset-password")]
    [NoIdempotencyKey]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> ResetPassword(int id, PasswordRequest body, CancellationToken cancellationToken)
    {
        await commands.ExecuteAsync(new ResetUserPassword(id, body.NewPassword!), cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Locks the account until an Admin unlocks it. Its tokens stop working at once. 409 cannot_lock_own_account;
    /// 409 last_admin if no other Admin could sign in afterwards.
    /// </summary>
    [HttpPost("{id:int}/lock")]
    public Task<UserDetails> Lock(int id, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new LockUser(id), cancellationToken);

    /// <summary>Unlocks the account, whether an Admin locked it or too many wrong passwords did.</summary>
    [HttpPost("{id:int}/unlock")]
    public Task<UserDetails> Unlock(int id, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new UnlockUser(id), cancellationToken);
}
