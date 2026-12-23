namespace Erp.Shared.Contracts.Core;

/// <summary>
/// Employees (core.employee), as HR changes them: HR's hire and leave commands call this, in the same transaction
/// as their own hr.* rows. Owner: ceksioglu (Core). Used by HR.
/// </summary>
public interface IEmployees
{
    /// <summary>Adds an active employee, numbered E-0001, E-0002, ... 409 employee_email_taken.</summary>
    Task<CreatedEmployee> CreateAsync(EmployeeDetails details, CancellationToken cancellationToken);

    /// <summary>Replaces the employee's name and contact details. 404 employee_not_found, 409 employee_email_taken or employee_details_changed for a stale expected snapshot.</summary>
    Task UpdateAsync(int employeeId, EmployeeDetails details, CancellationToken cancellationToken, EmployeeDetails? expected = null);

    /// <summary>
    /// Makes the employee inactive: they can no longer sign in or record anything (CORE-2), and sessions they still
    /// have open end at once, so they can't read anything either. First the CORE-9 check,
    /// as IAdminAccounts does: 409 last_admin if their account is the last Admin who can sign in. 404 employee_not_found.
    /// Changing only an hr.employment status (on leave, suspended) still needs IAdminAccounts.EnsureEmployeeCanLeaveAsync.
    /// </summary>
    Task DeactivateAsync(int employeeId, CancellationToken cancellationToken);

    /// <summary>
    /// Makes the employee active again. Call it before changing or adding the hr.employment row, because that row
    /// tells the two cases apart. Back from leave or suspension (ON_LEAVE, SUSPENDED), they sign in as before.
    /// Otherwise it's a rehire, and their old account, if any, stays locked until an Admin unlocks it (CORE-10), so
    /// HR can't give earlier roles back. Does nothing if they're already active. 404 employee_not_found.
    /// </summary>
    Task ReactivateAsync(int employeeId, CancellationToken cancellationToken);
}

/// <summary>An employee's name and contact details.</summary>
/// <param name="FirstName">Up to 50 characters.</param>
/// <param name="LastName">Up to 50 characters.</param>
/// <param name="Email">Unique, up to 120 characters.</param>
/// <param name="Phone">Up to 20 characters.</param>
public sealed record EmployeeDetails(string FirstName, string LastName, string? Email, string? Phone);

/// <summary>A new employee's id and the number they were given.</summary>
public sealed record CreatedEmployee(int Id, string EmployeeNo);
