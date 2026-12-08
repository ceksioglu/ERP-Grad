using Microsoft.AspNetCore.Identity;

namespace Erp.Core.Accounts;

/// <summary>A sign-in account (auth.user). Each belongs to one employee, and each employee has at most one.</summary>
public sealed class AppUser : IdentityUser<int>
{
    /// <summary>The core.employee this account signs in as. Documents are recorded under this employee.</summary>
    public int EmployeeId { get; set; }
}
