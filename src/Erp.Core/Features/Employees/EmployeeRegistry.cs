using Erp.Core.Accounts;
using Erp.Core.Data;
using Erp.Core.Errors;
using Erp.Core.Features.MasterData;
using Erp.Core.Features.Users;
using Erp.Shared.Contracts.Core;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Erp.Shared.Validation;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Erp.Core.Features.Employees;

/// <summary>The real <see cref="IEmployees"/>, for HR.</summary>
internal sealed class EmployeeRegistry(CoreDbContext core, AuthDbContext auth, UserManager<AppUser> users, IAdminAccounts admins) : IEmployees
{
    public async Task<CreatedEmployee> CreateAsync(EmployeeDetails details, CancellationToken cancellationToken)
    {
        var employee = new Employee { EmployeeNo = await core.NextNumberAsync(NumberSeries.Employee, cancellationToken), IsActive = true };
        Apply(details, employee);
        core.Employees.Add(employee);
        await core.SaveChangesAsync(cancellationToken);
        return new CreatedEmployee(employee.EmployeeId, employee.EmployeeNo);
    }

    public async Task UpdateAsync(int employeeId, EmployeeDetails details, CancellationToken cancellationToken, EmployeeDetails? expected = null)
    {
        var employee = await LockAsync(employeeId, cancellationToken);
        var current = new EmployeeDetails(employee.FirstName, employee.LastName, employee.Email, employee.Phone);
        if (current == details) return; // Replaying an already-applied PUT changes nothing.
        if (expected is not null && current != expected) throw new ErpException(CoreErrors.EmployeeDetailsChanged);
        Apply(details, employee);
        await core.SaveChangesAsync(cancellationToken);
    }

    public async Task DeactivateAsync(int employeeId, CancellationToken cancellationToken)
    {
        await admins.EnsureEmployeeCanLeaveAsync(employeeId, cancellationToken); // locks the employee, then the Admin role
        (await LockAsync(employeeId, cancellationToken)).IsActive = false;
        await core.SaveChangesAsync(cancellationToken);
        if (await AccountIdAsync(employeeId, cancellationToken) is { } id)
        {
            // Their writes are refused anyway (CORE-2). This also stops them reading with a session that's still open.
            (await users.UpdateSecurityStampAsync(await auth.LockAccountAsync(id, cancellationToken))).ThrowIfFailed();
        }
    }

    public async Task ReactivateAsync(int employeeId, CancellationToken cancellationToken)
    {
        var employee = await LockAsync(employeeId, cancellationToken);
        if (employee.IsActive)
        {
            return;
        }
        employee.IsActive = true;
        await core.SaveChangesAsync(cancellationToken);
        if (!await IsAwayAsync(employeeId, cancellationToken))
        {
            await LockAccountOfAsync(employeeId, cancellationToken); // CORE-10
        }
    }

    /// <summary>
    /// Whether the employee is on leave or suspended, so this is a return to the same job. Anything else counts as a
    /// rehire, also a period that's already ACTIVE: if a caller gets the order wrong, the account is locked, not opened.
    /// </summary>
    private Task<bool> IsAwayAsync(int employeeId, CancellationToken cancellationToken) =>
        core.Database.SqlQuery<bool>(
                $"""
                SELECT EXISTS (SELECT 1 FROM hr.employment
                               WHERE employee_id = {employeeId} AND left_on IS NULL AND status IN ('ON_LEAVE', 'SUSPENDED')) AS "Value"
                """)
            .SingleAsync(cancellationToken);

    /// <summary>
    /// Locks the employee's account, if they have one, until an Admin unlocks it. No CORE-9 check: the employee was
    /// inactive until now, so they weren't an Admin who could sign in.
    /// </summary>
    private async Task LockAccountOfAsync(int employeeId, CancellationToken cancellationToken)
    {
        if (await AccountIdAsync(employeeId, cancellationToken) is { } id)
        {
            await users.LockUntilUnlockedAsync(await auth.LockAccountAsync(id, cancellationToken));
        }
    }

    private Task<int?> AccountIdAsync(int employeeId, CancellationToken cancellationToken) =>
        auth.Users
            .Where(user => user.EmployeeId == employeeId)
            .Select(user => (int?)user.Id)
            .SingleOrDefaultAsync(cancellationToken);

    private static void Apply(EmployeeDetails details, Employee employee)
    {
        employee.FirstName = details.FirstName;
        employee.LastName = details.LastName;
        employee.Email = Input.OrNull(details.Email);
        employee.Phone = Input.OrNull(details.Phone);
    }

    private async Task<Employee> LockAsync(int employeeId, CancellationToken cancellationToken) =>
        (await core.Employees.FromSql($"SELECT * FROM core.employee WHERE employee_id = {employeeId} FOR NO KEY UPDATE").ToListAsync(cancellationToken)).SingleOrDefault()
        ?? throw new ErpException(CoreErrors.EmployeeNotFound, employeeId);
}

/// <summary>An employee, as anyone signed in may see them. Salaries are HR's, behind Read.Salaries.</summary>
/// <param name="EmployeeId">The employee's id.</param>
/// <param name="EmployeeNo">Their number, such as E-0003.</param>
/// <param name="FirstName">First name.</param>
/// <param name="LastName">Last name.</param>
/// <param name="Email">Email address.</param>
/// <param name="Phone">Phone number.</param>
/// <param name="IsActive">False once they've left: they can't sign in or record anything.</param>
public sealed record EmployeeView(int EmployeeId, string EmployeeNo, string FirstName, string LastName, string? Email, string? Phone, bool IsActive);

/// <summary>Reads employees.</summary>
public sealed class EmployeeQueries(CoreDbContext core)
{
    /// <summary>Employees by number; <paramref name="search"/> matches part of the number or name, ignoring case.</summary>
    public Task<Paged<EmployeeView>> ListAsync(string? search, bool includeInactive, PageRequest paging, CancellationToken cancellationToken)
    {
        var pattern = Search.Contains(search);
        return Project(core.Employees
                .Where(employee => (includeInactive || employee.IsActive)
                                   && (pattern == null || EF.Functions.ILike(employee.EmployeeNo, pattern, Search.Escape)
                                                       || EF.Functions.ILike(employee.FirstName + " " + employee.LastName, pattern, Search.Escape)))
                .OrderBy(employee => employee.EmployeeNo))
            .ToPageAsync(paging, cancellationToken);
    }

    /// <summary>One employee, or 404 employee_not_found.</summary>
    public async Task<EmployeeView> GetAsync(int employeeId, CancellationToken cancellationToken) =>
        await Project(core.Employees.Where(employee => employee.EmployeeId == employeeId)).SingleOrDefaultAsync(cancellationToken)
        ?? throw new ErpException(CoreErrors.EmployeeNotFound, employeeId);

    // Filter and sort before this: EF can't translate a condition on a record it built.
    private static IQueryable<EmployeeView> Project(IQueryable<Employee> employees) =>
        employees.AsNoTracking().Select(employee => new EmployeeView(
            employee.EmployeeId, employee.EmployeeNo, employee.FirstName, employee.LastName, employee.Email, employee.Phone, employee.IsActive));
}
