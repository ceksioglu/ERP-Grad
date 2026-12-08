using Erp.Core.Data;
using Erp.Core.Errors;
using Erp.Core.Features.MasterData;
using Erp.Shared.Contracts.Core;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Erp.Shared.Validation;
using Microsoft.EntityFrameworkCore;

namespace Erp.Core.Features.Employees;

/// <summary>The real <see cref="IEmployees"/>, for HR.</summary>
internal sealed class EmployeeRegistry(CoreDbContext core, IAdminAccounts admins) : IEmployees
{
    public async Task<CreatedEmployee> CreateAsync(EmployeeDetails details, CancellationToken cancellationToken)
    {
        var employee = new Employee { EmployeeNo = await core.NextNumberAsync(NumberSeries.Employee, cancellationToken), IsActive = true };
        Apply(details, employee);
        core.Employees.Add(employee);
        await core.SaveChangesAsync(cancellationToken);
        return new CreatedEmployee(employee.EmployeeId, employee.EmployeeNo);
    }

    public async Task UpdateAsync(int employeeId, EmployeeDetails details, CancellationToken cancellationToken)
    {
        Apply(details, await LockAsync(employeeId, cancellationToken));
        await core.SaveChangesAsync(cancellationToken);
    }

    public async Task DeactivateAsync(int employeeId, CancellationToken cancellationToken)
    {
        await admins.EnsureEmployeeCanLeaveAsync(employeeId, cancellationToken); // locks the employee, then the Admin role
        (await LockAsync(employeeId, cancellationToken)).IsActive = false;
        await core.SaveChangesAsync(cancellationToken);
    }

    public async Task ReactivateAsync(int employeeId, CancellationToken cancellationToken)
    {
        (await LockAsync(employeeId, cancellationToken)).IsActive = true;
        await core.SaveChangesAsync(cancellationToken);
    }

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
