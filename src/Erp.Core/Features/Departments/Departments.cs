using System.ComponentModel.DataAnnotations;
using Erp.Core.Data;
using Erp.Core.Errors;
using Erp.Shared.Commands;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Erp.Shared.Validation;
using Microsoft.EntityFrameworkCore;

namespace Erp.Core.Features.Departments;

/// <summary>A department. Departments form a tree through their parent.</summary>
/// <param name="DepartmentId">The department's id.</param>
/// <param name="DepartmentCode">A short code, such as SAT.</param>
/// <param name="DepartmentName">Its name.</param>
/// <param name="Description">What it does.</param>
/// <param name="Location">Where it is.</param>
/// <param name="ParentDepartmentId">The department it belongs to, if any.</param>
/// <param name="ParentDepartmentCode">That department's code.</param>
/// <param name="IsActive">False once retired.</param>
public sealed record DepartmentDetails(
    int DepartmentId, string DepartmentCode, string DepartmentName, string? Description, string? Location,
    int? ParentDepartmentId, string? ParentDepartmentCode, bool IsActive);

/// <param name="DepartmentCode">A short, unique code, such as SAT.</param>
/// <param name="DepartmentName">A unique name.</param>
/// <param name="Description">What it does.</param>
/// <param name="Location">Where it is.</param>
/// <param name="ParentDepartmentId">The department it belongs to; empty for a top-level one.</param>
public sealed record DepartmentRequest(
    [Required, StringLength(10)] string? DepartmentCode,
    [Required, StringLength(100)] string? DepartmentName,
    string? Description,
    [StringLength(100)] string? Location,
    int? ParentDepartmentId)
{
    internal void ApplyTo(Department department)
    {
        department.DepartmentCode = DepartmentCode!;
        department.DepartmentName = DepartmentName!;
        department.Description = Input.OrNull(Description);
        department.Location = Input.OrNull(Location);
        department.ParentDepartmentId = ParentDepartmentId;
    }
}

public sealed record CreateDepartment(DepartmentRequest Department) : ICreateCommand<DepartmentDetails>;

/// <summary>Changes a department. Its parent can't be itself or one of its own sub-departments.</summary>
public sealed record UpdateDepartment(int DepartmentId, DepartmentRequest Department) : ICommand<DepartmentDetails>;

/// <summary>Retires a department or brings it back. One with staff can't be retired (HR-8).</summary>
public sealed record SetDepartmentActive(int DepartmentId, bool Active) : ICommand<DepartmentDetails>;

internal sealed class DepartmentHandlers(CoreDbContext core, DepartmentQueries queries, TimeProvider time)
    : ICommandHandler<CreateDepartment, DepartmentDetails>, ICommandHandler<UpdateDepartment, DepartmentDetails>, ICommandHandler<SetDepartmentActive, DepartmentDetails>
{
    public async Task<DepartmentDetails> HandleAsync(CreateDepartment command, CancellationToken cancellationToken)
    {
        var department = new Department { IsActive = true };
        command.Department.ApplyTo(department);
        core.Departments.Add(department);
        await core.SaveChangesAsync(cancellationToken); // a missing parent is 400 parent_department_not_found
        return await queries.GetAsync(department.DepartmentId, cancellationToken);
    }

    public async Task<DepartmentDetails> HandleAsync(UpdateDepartment command, CancellationToken cancellationToken)
    {
        // Changes to the tree take turns, so two moves at once can't close a loop between them.
        await core.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext('core.department tree'))", cancellationToken);
        var department = await LockAsync(command.DepartmentId, blockNewReferences: false, cancellationToken);
        if (command.Department.ParentDepartmentId is { } parent && parent != department.DepartmentId)
        {
            var aboveParent = await core.Database.SqlQuery<int>(
                    $"""
                    WITH RECURSIVE up AS (
                        SELECT department_id, parent_department_id FROM core.department WHERE department_id = {parent}
                        UNION ALL
                        SELECT d.department_id, d.parent_department_id FROM core.department d JOIN up ON d.department_id = up.parent_department_id)
                    SELECT department_id AS "Value" FROM up
                    """)
                .ToListAsync(cancellationToken);
            if (aboveParent.Contains(department.DepartmentId))
            {
                var parentCode = await core.Departments.Where(row => row.DepartmentId == parent).Select(row => row.DepartmentCode).SingleAsync(cancellationToken);
                throw new ErpException(CoreErrors.DepartmentLoop, department.DepartmentCode, parentCode);
            }
        }
        command.Department.ApplyTo(department);
        await core.SaveChangesAsync(cancellationToken); // its own parent is 400 department_own_parent
        return await queries.GetAsync(department.DepartmentId, cancellationToken);
    }

    public async Task<DepartmentDetails> HandleAsync(SetDepartmentActive command, CancellationToken cancellationToken)
    {
        var department = await LockAsync(command.DepartmentId, blockNewReferences: !command.Active, cancellationToken);
        if (!command.Active && department.IsActive && await StaffAsync(department.DepartmentId, cancellationToken) is > 0 and var staff)
        {
            throw new ErpException(CoreErrors.DepartmentHasStaff, department.DepartmentCode, staff);
        }
        department.IsActive = command.Active;
        await core.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(department.DepartmentId, cancellationToken);
    }

    /// <summary>
    /// HR-8: how many people are assigned to the department today or later, whether at work, on leave or suspended. The
    /// last day of an assignment is still a day in the department, so someone moving tomorrow counts. Someone who has
    /// left the company doesn't, not even on their last working day (HR-4), so the department can close the day they leave.
    /// </summary>
    private async Task<int> StaffAsync(int departmentId, CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        return await core.Database.SqlQuery<int>(
                $"""
                SELECT count(DISTINCT employment_id)::int AS "Value"
                FROM hr.assignment JOIN hr.employment USING (employment_id)
                WHERE department_id = {departmentId}
                  AND (ends_on IS NULL OR ends_on >= {today})
                  AND (left_on IS NULL OR left_on > {today})
                """)
            .SingleAsync(cancellationToken);
    }

    /// <summary>
    /// Loads the department for changing and locks it until the command ends. With <paramref name="blockNewReferences"/>,
    /// FOR UPDATE: an assignment saved meanwhile (its foreign key check) is either finished and counted, or waits.
    /// </summary>
    private async Task<Department> LockAsync(int departmentId, bool blockNewReferences, CancellationToken cancellationToken) =>
        (blockNewReferences
            ? await core.Departments.FromSql($"SELECT * FROM core.department WHERE department_id = {departmentId} FOR UPDATE").ToListAsync(cancellationToken)
            : await core.Departments.FromSql($"SELECT * FROM core.department WHERE department_id = {departmentId} FOR NO KEY UPDATE").ToListAsync(cancellationToken))
        .SingleOrDefault()
        ?? throw new ErpException(CoreErrors.DepartmentNotFound, departmentId);
}

/// <summary>Reads departments.</summary>
public sealed class DepartmentQueries(CoreDbContext core)
{
    /// <summary>Departments by code.</summary>
    public Task<Paged<DepartmentDetails>> ListAsync(bool includeInactive, PageRequest paging, CancellationToken cancellationToken) =>
        Project(core.Departments.Where(department => includeInactive || department.IsActive).OrderBy(department => department.DepartmentCode))
            .ToPageAsync(paging, cancellationToken);

    /// <summary>One department, or 404 department_not_found.</summary>
    public async Task<DepartmentDetails> GetAsync(int departmentId, CancellationToken cancellationToken) =>
        await Project(core.Departments.Where(department => department.DepartmentId == departmentId)).SingleOrDefaultAsync(cancellationToken)
        ?? throw new ErpException(CoreErrors.DepartmentNotFound, departmentId);

    // Filter and sort before this: EF can't translate a condition on a record it built.
    private static IQueryable<DepartmentDetails> Project(IQueryable<Department> departments) =>
        departments.AsNoTracking().Select(department => new DepartmentDetails(
            department.DepartmentId, department.DepartmentCode, department.DepartmentName, department.Description, department.Location,
            department.ParentDepartmentId, department.ParentDepartment == null ? null : department.ParentDepartment.DepartmentCode, department.IsActive));
}
