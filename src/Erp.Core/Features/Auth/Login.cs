using System.ComponentModel.DataAnnotations;
using Erp.Core.Accounts;
using Erp.Core.Errors;
using Erp.Shared.Errors;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Identity;

namespace Erp.Core.Features.Auth;

/// <param name="UserName">The account's username, for example "production".</param>
/// <param name="Password">The account's password.</param>
public sealed record LoginRequest([Required] string? UserName, [Required] string? Password);

/// <summary>
/// Checks the password and issues an access token. Not a command: nobody is signed in yet, and it records
/// nothing but Identity's count of wrong passwords. Five wrong passwords in a row lock the account for five minutes.
/// </summary>
public sealed class LoginHandler(
    UserManager<AppUser> users,
    SignInManager<AppUser> signIn,
    IEmployeeStatus employees,
    AccessTokens tokens)
{
    // Checked against when the username is unknown, so that takes as long as a wrong password.
    private static string? unknownUserHash;

    public async Task<LoginResponse> HandleAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        // An unknown username and a wrong password get the same answer, in the same time, so usernames can't be guessed.
        var user = await users.FindByNameAsync(request.UserName!);
        if (user is null)
        {
            var nobody = new AppUser();
            unknownUserHash ??= users.PasswordHasher.HashPassword(nobody, Guid.NewGuid().ToString());
            users.PasswordHasher.VerifyHashedPassword(nobody, unknownUserHash, request.Password!);
            throw new ErpException(CoreErrors.InvalidCredentials);
        }
        var result = await signIn.CheckPasswordSignInAsync(user, request.Password!, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            throw new ErpException(CoreErrors.AccountLocked);
        }
        if (!result.Succeeded)
        {
            throw new ErpException(CoreErrors.InvalidCredentials);
        }
        // CORE-2, HR-9: on leave, suspended or former employees can't sign in.
        if (!await employees.IsActiveAsync(user.EmployeeId, cancellationToken))
        {
            throw new ErpException(SharedErrors.EmployeeNotActive);
        }
        return tokens.Create(user, await users.GetRolesAsync(user));
    }
}
