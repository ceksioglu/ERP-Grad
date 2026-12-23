using System.ComponentModel.DataAnnotations;
using Erp.HR.Data;
using Erp.HR.Errors;
using Erp.Shared.Commands;
using Erp.Shared.Errors;
using Microsoft.EntityFrameworkCore;

namespace Erp.HR.Features;

public sealed record AssignmentRequest(
    [Range(1, int.MaxValue)] int EmployeeId,
    [Range(1, int.MaxValue)] int DepartmentId,
    [Range(1, int.MaxValue)] int PositionId,
    [Range(1, int.MaxValue)] int? SupervisorAssignmentId,
    [Required] DateOnly? StartsOn);

public sealed record AssignmentSaved(int AssignmentId, int EmployeeId, DateOnly StartsOn);
public sealed record AssignmentOption(int Id, string Label, string Code);
public sealed record SupervisorOption(int Id, string Label, string Code, int EmployeeId);
public sealed record EmployeeOption(int Id, string Label, string Code, DateOnly HiredOn);
public sealed record AssignmentOptions(DateOnly Today, IReadOnlyList<EmployeeOption> Employees,
    IReadOnlyList<AssignmentOption> Departments, IReadOnlyList<AssignmentOption> Positions,
    IReadOnlyList<SupervisorOption> Supervisors, IReadOnlyList<AssignmentOption> HistoryEmployees);
public sealed record AssignmentHistoryRow(int AssignmentId, string Department, string Position, string? Supervisor,
    DateOnly StartsOn, DateOnly? EndsOn, string DepartmentCode, string PositionCode);

public sealed record SaveAssignment(AssignmentRequest Request) : ICreateCommand<AssignmentSaved>;

internal sealed class SaveAssignmentHandler(HRDbContext db, TimeProvider time) : ICommandHandler<SaveAssignment, AssignmentSaved>
{
    public async Task<AssignmentSaved> HandleAsync(SaveAssignment command, CancellationToken ct)
    {
        var input = command.Request;
        var day = input.StartsOn!.Value;
        var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        if (day > today)
            throw new ErpException(HrErrors.EmployeeDate);

        // Serialize transfers while checking the supervisor graph, so concurrent transfers
        // cannot use each other's soon-to-be-closed assignments or introduce a cycle.
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(192024, 17)", ct);
        var employment = await db.Employments
            .FromSql($"""
                SELECT * FROM hr.employment
                WHERE employee_id = {input.EmployeeId} AND status = 'ACTIVE' AND left_on IS NULL
                FOR NO KEY UPDATE
                """)
            .SingleOrDefaultAsync(ct);
        if (employment is null || employment.HiredOn > day ||
            !await db.Employees.AnyAsync(e => e.EmployeeId == input.EmployeeId && e.IsActive, ct))
            throw new ErpException(HrErrors.EmployeeDate);

        // Keep the destination department active through the assignment transaction.
        // PostgreSQL rechecks is_active if a concurrent deactivation commits while this lock waits.
        var department = await db.Departments
            .FromSql($"""
                SELECT * FROM core.department
                WHERE department_id = {input.DepartmentId} AND is_active
                FOR SHARE
                """)
            .AsNoTracking()
            .SingleOrDefaultAsync(ct);
        if (department is null ||
            !await db.Positions.AnyAsync(pos => pos.PositionId == input.PositionId && pos.IsActive, ct))
            throw new ErpException(HrErrors.InvalidSelection);

        if (input.SupervisorAssignmentId is int manager)
            await EnsureSupervisorAsync(manager, input.EmployeeId, day, ct);

        var rows = db.Assignments.Where(a => a.EmploymentId == employment.EmploymentId);
        if (await rows.AnyAsync(a => a.StartsOn >= day || a.EndsOn >= day, ct))
            throw new ErpException(HrErrors.DateOrder);

        var openRows = rows.Where(a => a.EndsOn == null);
        var closingIds = openRows.Select(a => (int?)a.AssignmentId);
        // HR-10 applies at each report's start, so a backdated closure must not invalidate it.
        if (await db.Assignments.AnyAsync(a => a.StartsOn >= day && closingIds.Contains(a.SupervisorAssignmentId), ct))
            throw new ErpException(HrErrors.SupervisorPeriodInUse);

        // Close before inserting: the exclusion constraint is checked for each statement.
        await openRows
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.EndsOn, day.AddDays(-1)), ct);
        var assignment = new Assignment
        {
            EmploymentId = employment.EmploymentId,
            DepartmentId = input.DepartmentId,
            PositionId = input.PositionId,
            SupervisorAssignmentId = input.SupervisorAssignmentId,
            StartsOn = day,
        };
        db.Assignments.Add(assignment);
        await db.SaveChangesAsync(ct);
        return new AssignmentSaved(assignment.AssignmentId, input.EmployeeId, day);
    }

    private async Task EnsureSupervisorAsync(int managerId, int employeeId, DateOnly day, CancellationToken ct)
    {
        var managerEmployeeId = await SupervisorPeriods.Covering(db, day)
            .Where(a => a.AssignmentId == managerId)
            .Select(a => (int?)a.Employment.EmployeeId)
            .SingleOrDefaultAsync(ct);
        if (managerEmployeeId is null)
            throw new ErpException(HrErrors.SupervisorDate);

        // The FK preserves the original assignment for history. For the hierarchy, follow its employee
        // through later assignments. Edges must coexist on at least one day to form a cycle.
        var path = new HashSet<int> { employeeId };
        var periodsByEmployee = new Dictionary<int, IReadOnlyList<SupervisorEdge>>();
        await WalkAsync(managerEmployeeId.Value, day, DateOnly.MaxValue);

        async Task WalkAsync(int current, DateOnly since, DateOnly through)
        {
            if (!path.Add(current))
                throw new ErpException(HrErrors.SupervisorCycle);

            if (!periodsByEmployee.TryGetValue(current, out var edges))
            {
                edges = await db.Assignments.AsNoTracking()
                    .Where(a => a.Employment.EmployeeId == current && a.SupervisorAssignmentId != null &&
                        (a.EndsOn == null || a.EndsOn >= day) &&
                        (a.Employment.LeftOn == null || a.Employment.LeftOn >= day))
                    .Select(a => new SupervisorEdge(a.SupervisorAssignment!.Employment.EmployeeId,
                        a.StartsOn, a.EndsOn, a.Employment.HiredOn, a.Employment.LeftOn))
                    .ToListAsync(ct);
                periodsByEmployee.Add(current, edges);
            }

            foreach (var edge in edges)
            {
                var start = since > edge.StartsOn ? since : edge.StartsOn;
                if (edge.HiredOn > start)
                    start = edge.HiredOn;

                var end = through;
                if (edge.EndsOn is DateOnly assignmentEnd && assignmentEnd < end)
                    end = assignmentEnd;
                if (edge.LeftOn is DateOnly employmentEnd && employmentEnd < end)
                    end = employmentEnd;

                if (start <= end)
                    await WalkAsync(edge.ManagerEmployeeId, start, end);
            }

            path.Remove(current);
        }
    }

    private sealed record SupervisorEdge(int ManagerEmployeeId, DateOnly StartsOn, DateOnly? EndsOn,
        DateOnly HiredOn, DateOnly? LeftOn);
}

internal static class SupervisorPeriods
{
    // Current employment status cannot reconstruct past leave or separation. Use the recorded period.
    internal static IQueryable<Assignment> Covering(HRDbContext db, DateOnly day) =>
        db.Assignments.AsNoTracking().Where(a =>
            a.StartsOn <= day && (a.EndsOn == null || a.EndsOn >= day) &&
            a.Employment.HiredOn <= day && (a.Employment.LeftOn == null || a.Employment.LeftOn >= day));
}

public sealed class AssignmentQueries(HRDbContext db, TimeProvider time)
{
    public async Task<AssignmentOptions> OptionsAsync(DateOnly? startsOn, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        var employees = await (
            from e in db.Employees.AsNoTracking()
            join j in db.Employments on e.EmployeeId equals j.EmployeeId
            where e.IsActive && j.Status == "ACTIVE" && j.LeftOn == null && j.HiredOn <= today
            orderby e.LastName, e.FirstName, e.EmployeeId
            select new EmployeeOption(e.EmployeeId, e.FirstName + " " + e.LastName, e.EmployeeNo, j.HiredOn)
        ).ToListAsync(ct);
        var departments = await db.Departments.AsNoTracking().Where(d => d.IsActive).OrderBy(d => d.DepartmentName)
            .Select(d => new AssignmentOption(d.DepartmentId, d.DepartmentName, d.DepartmentCode)).ToListAsync(ct);
        var positions = await db.Positions.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.PositionTitle)
            .Select(p => new AssignmentOption(p.PositionId, p.PositionTitle, p.PositionCode)).ToListAsync(ct);
        var day = startsOn ?? today;
        var supervisors = await (
            from a in SupervisorPeriods.Covering(db, day)
            join e in db.Employees.AsNoTracking() on a.Employment.EmployeeId equals e.EmployeeId
            where day <= today
            orderby e.LastName, e.FirstName, a.AssignmentId
            select new SupervisorOption(a.AssignmentId, e.FirstName + " " + e.LastName, e.EmployeeNo, e.EmployeeId)
        ).ToListAsync(ct);
        var historyEmployees = await db.Employees.AsNoTracking()
            .Where(e => e.Employments.Any())
            .OrderBy(e => e.LastName).ThenBy(e => e.FirstName).ThenBy(e => e.EmployeeId)
            .Select(e => new AssignmentOption(e.EmployeeId, e.FirstName + " " + e.LastName, e.EmployeeNo))
            .ToListAsync(ct);
        return new AssignmentOptions(today, employees, departments, positions, supervisors, historyEmployees);
    }

    public async Task<IReadOnlyList<AssignmentHistoryRow>> HistoryAsync(int employeeId, CancellationToken ct)
    {
        if (!await db.Employees.AnyAsync(e => e.EmployeeId == employeeId, ct))
            throw new ErpException(HrErrors.EmployeeNotFound);
        var supervisors =
            from a in db.Assignments
            join j in db.Employments on a.EmploymentId equals j.EmploymentId
            join e in db.Employees on j.EmployeeId equals e.EmployeeId
            select new { a.AssignmentId, Name = e.FirstName + " " + e.LastName };
        return await (
            from a in db.Assignments.AsNoTracking()
            join j in db.Employments on a.EmploymentId equals j.EmploymentId
            join d in db.Departments on a.DepartmentId equals d.DepartmentId
            join p in db.Positions on a.PositionId equals p.PositionId
            join s in supervisors on a.SupervisorAssignmentId equals (int?)s.AssignmentId into optional
            from s in optional.DefaultIfEmpty()
            where j.EmployeeId == employeeId
            orderby a.StartsOn descending, a.AssignmentId descending
            select new AssignmentHistoryRow(a.AssignmentId, d.DepartmentName, p.PositionTitle,
                a.SupervisorAssignmentId == null ? null : s.Name, a.StartsOn, a.EndsOn, d.DepartmentCode, p.PositionCode)
        ).ToListAsync(ct);
    }
}
