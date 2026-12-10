using System.ComponentModel.DataAnnotations;
using Erp.Manufacturing.Data;
using Erp.Manufacturing.Errors;
using Erp.Manufacturing.Features.Engineering;
using Erp.Shared.Commands;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Microsoft.EntityFrameworkCore;

namespace Erp.Manufacturing.Features.WorkCenters;

/// <summary>A place on the shop floor where routing operations are done.</summary>
/// <param name="WorkCenterId">The work centre's id.</param>
/// <param name="WorkCenterCode">The short code people use, such as WC-KESIM.</param>
/// <param name="WorkCenterName">Its name.</param>
/// <param name="DepartmentId">The department it belongs to.</param>
/// <param name="DepartmentCode">That department's code.</param>
/// <param name="DepartmentName">That department's name.</param>
/// <param name="CapacityHoursPerDay">How many hours a day it can work.</param>
/// <param name="HourlyRate">What an hour there costs.</param>
/// <param name="IsActive">False once retired: new operations can't use it.</param>
public sealed record WorkCenterDetails(
    int WorkCenterId, string WorkCenterCode, string WorkCenterName, int DepartmentId, string DepartmentCode, string DepartmentName,
    decimal CapacityHoursPerDay, decimal? HourlyRate, bool IsActive);

/// <param name="WorkCenterCode">A short, unique code, such as WC-KESIM.</param>
/// <param name="WorkCenterName">Its name.</param>
/// <param name="DepartmentId">The active department it belongs to.</param>
/// <param name="CapacityHoursPerDay">How many hours a day it can work: more than 0, at most 24.</param>
/// <param name="HourlyRate">What an hour there costs. Leave it out if unknown.</param>
public sealed record WorkCenterRequest(
    [Required, StringLength(15)] string? WorkCenterCode,
    [Required, StringLength(100)] string? WorkCenterName,
    [Required] int? DepartmentId,
    [Range(0.01, 24)] decimal CapacityHoursPerDay,
    [Range(0d, 99_999_999d)] decimal? HourlyRate);

public sealed record CreateWorkCenter(WorkCenterRequest WorkCenter) : ICreateCommand<WorkCenterDetails>;

public sealed record UpdateWorkCenter(int WorkCenterId, WorkCenterRequest WorkCenter) : ICommand<WorkCenterDetails>;

/// <summary>Activates or retires a work centre. One that a draft or approved routing uses can't be retired.</summary>
public sealed record SetWorkCenterActive(int WorkCenterId, bool Active) : ICommand<WorkCenterDetails>;

internal sealed class WorkCenterHandlers(ManufacturingDbContext db, WorkCenterQueries queries) :
    ICommandHandler<CreateWorkCenter, WorkCenterDetails>,
    ICommandHandler<UpdateWorkCenter, WorkCenterDetails>,
    ICommandHandler<SetWorkCenterActive, WorkCenterDetails>
{
    public async Task<WorkCenterDetails> HandleAsync(CreateWorkCenter command, CancellationToken cancellationToken)
    {
        await EnsureActiveDepartmentAsync(command.WorkCenter.DepartmentId!.Value, cancellationToken);
        var workCenter = new WorkCenter { IsActive = true };
        Apply(command.WorkCenter, workCenter);
        db.WorkCenters.Add(workCenter);
        await db.SaveChangesAsync(cancellationToken); // a code in use is 409 work_center_code_taken
        return await queries.GetAsync(workCenter.WorkCenterId, cancellationToken);
    }

    public async Task<WorkCenterDetails> HandleAsync(UpdateWorkCenter command, CancellationToken cancellationToken)
    {
        var workCenter = await LockAsync(command.WorkCenterId, cancellationToken);
        if (command.WorkCenter.DepartmentId != workCenter.DepartmentId)
        {
            await EnsureActiveDepartmentAsync(command.WorkCenter.DepartmentId!.Value, cancellationToken);
        }
        Apply(command.WorkCenter, workCenter);
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(workCenter.WorkCenterId, cancellationToken);
    }

    public async Task<WorkCenterDetails> HandleAsync(SetWorkCenterActive command, CancellationToken cancellationToken)
    {
        // Adding an operation locks its work centre FOR SHARE, so after this lock no new operation can start using it.
        var workCenter = await LockAsync(command.WorkCenterId, cancellationToken);
        if (!command.Active)
        {
            var user = await db.RoutingOperations
                .Where(operation => operation.WorkCenterId == workCenter.WorkCenterId && operation.Routing.Status != EngineeringStatus.Obsolete)
                .OrderBy(operation => operation.RoutingId)
                .Select(operation => new { operation.Routing.Item.ItemCode, operation.Routing.Revision })
                .FirstOrDefaultAsync(cancellationToken);
            if (user is not null)
            {
                throw new ErpException(ManufacturingErrors.WorkCenterInUse, workCenter.WorkCenterCode, user.ItemCode, user.Revision);
            }
        }
        workCenter.IsActive = command.Active;
        await db.SaveChangesAsync(cancellationToken);
        return await queries.GetAsync(workCenter.WorkCenterId, cancellationToken);
    }

    private static void Apply(WorkCenterRequest request, WorkCenter workCenter)
    {
        workCenter.WorkCenterCode = request.WorkCenterCode!.Trim();
        workCenter.WorkCenterName = request.WorkCenterName!.Trim();
        workCenter.DepartmentId = request.DepartmentId!.Value;
        workCenter.CapacityHoursPerDay = request.CapacityHoursPerDay;
        workCenter.HourlyRate = request.HourlyRate;
    }

    private async Task<WorkCenter> LockAsync(int workCenterId, CancellationToken cancellationToken) =>
        (await db.WorkCenters
            .FromSql($"SELECT * FROM engineering.work_center WHERE work_center_id = {workCenterId} FOR NO KEY UPDATE")
            .ToListAsync(cancellationToken)).SingleOrDefault()
        ?? throw new ErpException(ManufacturingErrors.WorkCenterNotFound, workCenterId);

    /// <summary>Locks the department FOR SHARE, so it can't be retired before the command commits.</summary>
    private async Task EnsureActiveDepartmentAsync(int departmentId, CancellationToken cancellationToken)
    {
        var department = (await db.Departments
                .FromSql($"SELECT * FROM core.department WHERE department_id = {departmentId} FOR SHARE")
                .AsNoTracking()
                .ToListAsync(cancellationToken)).SingleOrDefault()
            ?? throw new ErpException(ManufacturingErrors.UnknownDepartment, departmentId);
        if (!department.IsActive)
        {
            throw new ErpException(ManufacturingErrors.DepartmentInactive, department.DepartmentCode);
        }
    }
}

internal static class WorkCenterRows
{
    /// <summary>
    /// A work centre an operation is to use: it must exist (400 unknown_work_center) and be active (409
    /// work_center_inactive). Locked FOR SHARE, so it can't be retired before the command commits.
    /// </summary>
    public static async Task<WorkCenter> ActiveWorkCenterAsync(this ManufacturingDbContext db, int workCenterId, CancellationToken cancellationToken)
    {
        var workCenter = (await db.WorkCenters
                .FromSql($"SELECT * FROM engineering.work_center WHERE work_center_id = {workCenterId} FOR SHARE")
                .AsNoTracking()
                .ToListAsync(cancellationToken)).SingleOrDefault()
            ?? throw new ErpException(ManufacturingErrors.UnknownWorkCenter, workCenterId);
        return workCenter.IsActive ? workCenter : throw new ErpException(ManufacturingErrors.WorkCenterInactive, workCenter.WorkCenterCode);
    }
}

/// <summary>Reads work centres.</summary>
public sealed class WorkCenterQueries(ManufacturingDbContext db)
{
    public Task<Paged<WorkCenterDetails>> ListAsync(int? departmentId, bool includeInactive, PageRequest paging, CancellationToken cancellationToken) =>
        Details(db.WorkCenters.AsNoTracking()
                .Where(workCenter => includeInactive || workCenter.IsActive)
                .Where(workCenter => departmentId == null || workCenter.DepartmentId == departmentId)
                .OrderBy(workCenter => workCenter.WorkCenterCode))
            .ToPageAsync(paging, cancellationToken);

    /// <summary>One work centre, or 404 work_center_not_found.</summary>
    public async Task<WorkCenterDetails> GetAsync(int workCenterId, CancellationToken cancellationToken) =>
        await Details(db.WorkCenters.AsNoTracking().Where(workCenter => workCenter.WorkCenterId == workCenterId)).SingleOrDefaultAsync(cancellationToken)
        ?? throw new ErpException(ManufacturingErrors.WorkCenterNotFound, workCenterId);

    private static IQueryable<WorkCenterDetails> Details(IQueryable<WorkCenter> workCenters) =>
        workCenters.Select(workCenter => new WorkCenterDetails(
            workCenter.WorkCenterId, workCenter.WorkCenterCode, workCenter.WorkCenterName, workCenter.DepartmentId,
            workCenter.Department.DepartmentCode, workCenter.Department.DepartmentName,
            workCenter.CapacityHoursPerDay, workCenter.HourlyRate, workCenter.IsActive));
}
