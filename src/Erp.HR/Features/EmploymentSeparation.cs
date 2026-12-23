using System.ComponentModel.DataAnnotations;
using Erp.HR.Data;
using Erp.HR.Errors;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Core;
using Erp.Shared.Contracts.Manufacturing;
using Erp.Shared.Errors;
using Microsoft.EntityFrameworkCore;

namespace Erp.HR.Features;

public sealed record SeparationRequest(
    [Required] DateOnly? LeftOn,
    [Required, StringLength(12)] string Reason,
    [Range(1, int.MaxValue)] int ExpectedEmploymentId,
    [Required, StringLength(12)] string ExpectedStatus,
    [Required, Range(0, int.MaxValue)] int? ExpectedStatusEventId);

public sealed record SeparationSaved(int EmployeeId, int EmploymentId, DateOnly LeftOn, string Status, string Reason,
    int? ClosedAssignmentId, string StatusLabel = "");

public sealed record SeparateEmployee(int EmployeeId, SeparationRequest Request) : ICommand<SeparationSaved>;

internal sealed class SeparateEmployeeHandler(
    HRDbContext db, IEmployees employees, IProductionOrderQueries production, TimeProvider time)
    : ICommandHandler<SeparateEmployee, SeparationSaved>
{
    public async Task<SeparationSaved> HandleAsync(SeparateEmployee command, CancellationToken ct)
    {
        var request = command.Request;
        var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        // CORE-7 prohibits posting in the future. Backdating requires an authoritative cross-cycle
        // last-recorded-transaction date (HR-5), which the current contracts do not provide.
        if (request.LeftOn != today)
            throw new ErpException(HrErrors.SeparationToday, today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        if (request.Reason is not ("RESIGNED" or "RETIRED" or "TERMINATED" or "OTHER"))
            throw new ErpException(HrErrors.InvalidSeparationReason);

        // Same order as rehire/status: employee, then employment. The employee update lock also
        // serializes with Production deciding an assignee is active. Don't lock Production rows here.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT employee_id FROM core.employee WHERE employee_id = {command.EmployeeId} FOR NO KEY UPDATE", ct);
        if (!await db.Employees.AnyAsync(e => e.EmployeeId == command.EmployeeId, ct))
            throw new ErpException(HrErrors.EmployeeNotFound);

        var period = await db.Employments.FromSql(
            $"SELECT * FROM hr.employment WHERE employee_id = {command.EmployeeId} AND left_on IS NULL FOR NO KEY UPDATE")
            .SingleOrDefaultAsync(ct);
        if (period is null || period.EmploymentId != request.ExpectedEmploymentId ||
            period.Status != request.ExpectedStatus ||
            (await db.EmploymentStatusEvents.Where(e => e.EmploymentId == period.EmploymentId)
                .MaxAsync(e => (int?)e.StatusEventId, ct) ?? 0) != request.ExpectedStatusEventId)
            throw new ErpException(HrErrors.StaleEmploymentStatus);

        if (period.HiredOn > today || period.Status is not ("ACTIVE" or "ON_LEAVE" or "SUSPENDED"))
            throw new ErpException(HrErrors.InvalidSeparationState);

        // Closing on an inclusive today preserves every existing supervisor/assignment start.
        // Do not rewrite historical or unexpected future-dated imported assignments.
        var assigned = db.Assignments.Where(a => a.EmploymentId == period.EmploymentId);
        if (await assigned.AnyAsync(a => a.StartsOn > today || a.EndsOn > today, ct))
            throw new ErpException(HrErrors.InvalidSeparationState);
        var open = await assigned.SingleOrDefaultAsync(a => a.EndsOn == null, ct);
        if (open is not null && await db.Assignments.AnyAsync(
            a => a.SupervisorAssignmentId == open.AssignmentId && a.StartsOn > today, ct))
            throw new ErpException(HrErrors.SupervisorPeriodInUse);

        var unfinished = await production.OpenOrdersForAsync(command.EmployeeId, ct);
        if (unfinished.Count > 0)
            throw new ErpException(HrErrors.SeparationOpenProduction, string.Join(", ", unfinished.Select(order => order.OrderNo)));

        // Core checks the last usable Admin before deactivation. The tracked assignment and period
        // then commit in the same command transaction; foreign keys and authored records stay intact.
        await employees.DeactivateAsync(command.EmployeeId, ct);
        if (open is not null)
            open.EndsOn = today;
        period.LeftOn = today;
        period.Status = request.Reason == "RETIRED" ? "RETIRED" : "TERMINATED";
        period.LeavingReason = request.Reason;
        await db.SaveChangesAsync(ct);
        return new SeparationSaved(command.EmployeeId, period.EmploymentId, today, period.Status, request.Reason, open?.AssignmentId);
    }
}
