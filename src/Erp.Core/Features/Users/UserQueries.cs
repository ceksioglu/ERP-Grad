using Erp.Core.Accounts;
using Erp.Core.Data;
using Erp.Core.Errors;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Core.Features.Users;

/// <summary>An account, its employee and its roles.</summary>
/// <param name="UserId">The account's id.</param>
/// <param name="UserName">What the person types to sign in.</param>
/// <param name="EmployeeId">The employee the account records documents under.</param>
/// <param name="EmployeeNo">The employee's number, for example E-0003.</param>
/// <param name="EmployeeName">The employee's first and last name.</param>
/// <param name="EmployeeActive">False while the employee is on leave or suspended, or after they left: the account can't sign in then, and an Admin's doesn't count as one that can (CORE-2, CORE-9).</param>
/// <param name="Roles">Admin, Sales, Purchasing, Production and/or HR.</param>
/// <param name="Locked">True while the account can't sign in.</param>
/// <param name="LockedUntil">When a lockout after wrong passwords ends. Empty if the account isn't locked, or stays locked until an Admin unlocks it.</param>
public sealed record UserDetails(
    int UserId,
    string UserName,
    int EmployeeId,
    string EmployeeNo,
    string EmployeeName,
    bool EmployeeActive,
    IReadOnlyList<string> Roles,
    bool Locked,
    DateTimeOffset? LockedUntil);

/// <summary>Reads accounts. Inside a command it reads that command's own changes.</summary>
public sealed class UserQueries(AuthDbContext auth, CoreDbContext core, IEmployeeStatus employeeStatus, TimeProvider time)
{
    private sealed record Row(int UserId, string UserName, int EmployeeId, DateTimeOffset? LockoutEnd);

    // Filter and sort before this: EF can't translate a condition on a record it built.
    private static IQueryable<Row> Project(IQueryable<AppUser> users) =>
        users.AsNoTracking().Select(user => new Row(user.Id, user.UserName!, user.EmployeeId, user.LockoutEnd));

    /// <summary>Every account, by username.</summary>
    public async Task<Paged<UserDetails>> ListAsync(PageRequest paging, CancellationToken cancellationToken)
    {
        var page = await Project(auth.Users.OrderBy(user => user.UserName)).ToPageAsync(paging, cancellationToken);
        return new Paged<UserDetails>(await DetailsAsync(page.Items, cancellationToken), page.Page, page.PageSize, page.Total);
    }

    /// <summary>One account, or 404 user_not_found.</summary>
    public async Task<UserDetails> GetAsync(int userId, CancellationToken cancellationToken)
    {
        var row = await Project(auth.Users.Where(user => user.Id == userId)).SingleOrDefaultAsync(cancellationToken)
                  ?? throw new ErpException(CoreErrors.UserNotFound, userId);
        return (await DetailsAsync([row], cancellationToken))[0];
    }

    private async Task<IReadOnlyList<UserDetails>> DetailsAsync(IReadOnlyList<Row> rows, CancellationToken cancellationToken)
    {
        var userIds = rows.Select(row => row.UserId).ToList();
        var employeeIds = rows.Select(row => row.EmployeeId).ToList();
        var roles = await (
                from userRole in auth.UserRoles
                join role in auth.Roles on userRole.RoleId equals role.Id
                where userIds.Contains(userRole.UserId)
                select new { userRole.UserId, role.Name })
            .ToListAsync(cancellationToken);
        var employees = await core.Employees.AsNoTracking()
            .Where(employee => employeeIds.Contains(employee.EmployeeId))
            .ToDictionaryAsync(employee => employee.EmployeeId, cancellationToken);
        var active = await employeeStatus.ActiveAmongAsync(employeeIds, cancellationToken);

        var now = time.GetUtcNow();
        return
        [
            .. rows.Select(row =>
            {
                var employee = employees[row.EmployeeId];
                var locked = row.LockoutEnd > now;
                return new UserDetails(
                    row.UserId,
                    row.UserName,
                    row.EmployeeId,
                    employee.EmployeeNo,
                    $"{employee.FirstName} {employee.LastName}",
                    active.Contains(row.EmployeeId),
                    [.. roles.Where(role => role.UserId == row.UserId).Select(role => role.Name!).OrderBy(Rank)],
                    locked,
                    locked && row.LockoutEnd < AccountLock.Indefinite ? row.LockoutEnd : null);
            }),
        ];
    }

    private static int Rank(string role) => ErpRoles.All.ToList().IndexOf(role);
}
