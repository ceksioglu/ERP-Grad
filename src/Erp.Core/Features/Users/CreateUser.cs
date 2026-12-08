using System.ComponentModel.DataAnnotations;
using Erp.Core.Accounts;
using Erp.Core.Data;
using Erp.Core.Errors;
using Erp.Shared.Commands;
using Erp.Shared.Errors;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Erp.Core.Features.Users;

/// <param name="UserName">What the person types to sign in: English letters, digits and - . _ @ +</param>
/// <param name="EmployeeId">The employee the account belongs to. An employee has at most one account.</param>
/// <param name="Password">At least 8 characters, with an upper-case letter, a lower-case letter and a digit.</param>
/// <param name="Roles">Any of Admin, Sales, Purchasing, Production and HR. Without roles the account can only read.</param>
public sealed record NewUser(
    [Required, StringLength(256)] string? UserName,
    [Range(1, int.MaxValue)] int EmployeeId,
    [Required] string? Password,
    [Required] IReadOnlyList<string>? Roles)
{
    public CreateUser ToCommand() => new(UserName!, EmployeeId, Password!, Roles!);
}

/// <summary>An Admin creates an account for an employee.</summary>
public sealed record CreateUser(string UserName, int EmployeeId, string Password, IReadOnlyList<string> Roles) : ICreateCommand<UserDetails>;

internal sealed class CreateUserHandler(AuthDbContext auth, CoreDbContext core, UserManager<AppUser> users, UserQueries queries)
    : ICommandHandler<CreateUser, UserDetails>
{
    public async Task<UserDetails> HandleAsync(CreateUser command, CancellationToken cancellationToken)
    {
        var roles = AccountRows.RoleNames(command.Roles);
        if (!await core.Employees.AnyAsync(employee => employee.EmployeeId == command.EmployeeId, cancellationToken))
        {
            throw new ErpException(CoreErrors.UnknownEmployee, command.EmployeeId);
        }
        // The unique constraint catches two Admins doing this at once; this check gives the usual case a clear error.
        if (await auth.Users.AnyAsync(user => user.EmployeeId == command.EmployeeId, cancellationToken))
        {
            throw new ErpException(CoreErrors.EmployeeHasAccount);
        }

        var user = new AppUser { UserName = command.UserName, EmployeeId = command.EmployeeId };
        (await users.CreateAsync(user, command.Password)).ThrowIfFailed();
        (await users.AddToRolesAsync(user, roles)).ThrowIfFailed();
        return await queries.GetAsync(user.Id, cancellationToken);
    }
}
