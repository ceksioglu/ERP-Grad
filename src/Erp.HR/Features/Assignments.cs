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
public sealed record EmployeeOption(int Id, string Label, string Code, DateOnly HiredOn);
public sealed record AssignmentOptions(DateOnly Today, IReadOnlyList<EmployeeOption> Employees,
    IReadOnlyList<AssignmentOption> Departments, IReadOnlyList<AssignmentOption> Positions,
    IReadOnlyList<AssignmentOption> Supervisors);
public sealed record AssignmentHistoryRow(int AssignmentId, string Department, string Position, string? Supervisor,
    DateOnly StartsOn, DateOnly? EndsOn);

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

        if (!await db.Departments.AnyAsync(dept => dept.DepartmentId == input.DepartmentId && dept.IsActive, ct) ||
            !await db.Positions.AnyAsync(pos => pos.PositionId == input.PositionId && pos.IsActive, ct))
            throw new ErpException(HrErrors.InvalidSelection);

        if (input.SupervisorAssignmentId is int manager)
            await EnsureSupervisorAsync(manager, input.EmployeeId, day, ct);

        var rows = db.Assignments.Where(a => a.EmploymentId == employment.EmploymentId);
        if (await rows.AnyAsync(a => a.StartsOn >= day || a.EndsOn >= day, ct))
            throw new ErpException(HrErrors.DateOrder);

        // Close before inserting: the exclusion constraint is checked for each statement.
        await rows.Where(a => a.EndsOn == null)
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
        var graph = from a in db.Assignments.AsNoTracking()
                    join e in db.Employments on a.EmploymentId equals e.EmploymentId
                    join p in db.Employees on e.EmployeeId equals p.EmployeeId
                    select new
                    {
                        a.AssignmentId, a.SupervisorAssignmentId, a.StartsOn, a.EndsOn,
                        e.EmployeeId, e.HiredOn, e.LeftOn, e.Status, p.IsActive,
                    };

        var current = await graph.SingleOrDefaultAsync(x => x.AssignmentId == managerId, ct);
        if (current is null || !current.IsActive || current.Status != "ACTIVE" ||
            current.HiredOn > day || current.LeftOn < day || current.StartsOn > day || current.EndsOn < day)
            throw new ErpException(HrErrors.SupervisorDate);

        var seen = new HashSet<int>();
        while (current is not null)
        {
            if (current.EmployeeId == employeeId || !seen.Add(current.AssignmentId))
                throw new ErpException(HrErrors.SupervisorCycle);
            if (current.SupervisorAssignmentId is not int parent)
                break;
            current = await graph.SingleOrDefaultAsync(x => x.AssignmentId == parent, ct);
        }
    }
}

public sealed class AssignmentQueries(HRDbContext db, TimeProvider time)
{
    public async Task<AssignmentOptions> OptionsAsync(CancellationToken ct)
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
        var supervisors = await (
            from a in db.Assignments.AsNoTracking()
            join j in db.Employments on a.EmploymentId equals j.EmploymentId
            join e in db.Employees on j.EmployeeId equals e.EmployeeId
            where a.EndsOn == null && a.StartsOn <= today && j.Status == "ACTIVE" && j.LeftOn == null && e.IsActive
            orderby e.LastName, e.FirstName, a.AssignmentId
            select new AssignmentOption(a.AssignmentId, e.FirstName + " " + e.LastName, e.EmployeeNo)
        ).ToListAsync(ct);
        return new AssignmentOptions(today, employees, departments, positions, supervisors);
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
                s == null ? null : s.Name, a.StartsOn, a.EndsOn)
        ).ToListAsync(ct);
    }
}
