using System.ComponentModel.DataAnnotations;
using Erp.HR.Data;
using Erp.HR.Errors;
using Erp.HR.Resources;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Core;
using Erp.Shared.Errors;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace Erp.HR.Features;

public sealed record EmploymentStatusRequest(
    [Required, StringLength(12)] string Status,
    [Range(1, int.MaxValue)] int ExpectedEmploymentId,
    [Required, StringLength(12)] string ExpectedStatus,
    [Required, Range(0, int.MaxValue)] int? ExpectedStatusEventId);

public sealed record ChangeEmploymentStatus(int EmployeeId, EmploymentStatusRequest Request) : ICommand<EmploymentPeriod>;

internal sealed class ChangeEmploymentStatusHandler(
    HRDbContext db, IEmployees employees, TimeProvider time, IStringLocalizerFactory localizers, ICurrentUser user)
    : ICommandHandler<ChangeEmploymentStatus, EmploymentPeriod>
{
    public async Task<EmploymentPeriod> HandleAsync(ChangeEmploymentStatus command, CancellationToken cancellationToken)
    {
        const string active = "ACTIVE";
        const string leave = "ON_LEAVE";
        const string suspended = "SUSPENDED";
        var requested = command.Request.Status;
        if (requested is not (active or leave or suspended))
            throw new ErpException(HrErrors.InvalidEmploymentTransition);

        // Match rehire: lock Core first, then the open employment. Fetch the data via the module context.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT employee_id FROM core.employee WHERE employee_id = {command.EmployeeId} FOR NO KEY UPDATE", cancellationToken);
        if (!await db.Employees.AnyAsync(e => e.EmployeeId == command.EmployeeId, cancellationToken))
            throw new ErpException(HrErrors.EmployeeNotFound);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT employment_id FROM hr.employment WHERE employee_id = {command.EmployeeId} AND left_on IS NULL FOR NO KEY UPDATE",
            cancellationToken);
        var period = await db.Employments.SingleOrDefaultAsync(
            e => e.EmployeeId == command.EmployeeId && e.LeftOn == null, cancellationToken);

        if (period is null || period.EmploymentId != command.Request.ExpectedEmploymentId
            || period.Status != command.Request.ExpectedStatus)
            throw new ErpException(HrErrors.StaleEmploymentStatus);

        // The same period may return to the same named status. Its latest audit event differentiates those snapshots.
        var latestEventId = await db.EmploymentStatusEvents.Where(e => e.EmploymentId == period.EmploymentId)
            .MaxAsync(e => (int?)e.StatusEventId, cancellationToken) ?? 0;
        if (latestEventId != command.Request.ExpectedStatusEventId)
            throw new ErpException(HrErrors.StaleEmploymentStatus);

        if (period.HiredOn > DateOnly.FromDateTime(time.GetLocalNow().DateTime))
            throw new ErpException(HrErrors.InvalidEmploymentTransition);

        switch (period.Status, requested)
        {
            case (active, leave or suspended):
                // Core locks and verifies the remaining usable Admin accounts before deactivation.
                await employees.DeactivateAsync(command.EmployeeId, cancellationToken);
                break;
            case (leave or suspended, active):
                await employees.ReactivateAsync(command.EmployeeId, cancellationToken);
                break;
            default:
                throw new ErpException(HrErrors.InvalidEmploymentTransition);
        }

        // A temporary status is not a separation or transfer. Keep the same dates, reason and assignment rows.
        var statusEvent = new EmploymentStatusEvent
        {
            EmploymentId = period.EmploymentId,
            ActorEmployeeId = user.EmployeeId,
            OccurredAt = time.GetUtcNow().UtcDateTime,
            PreviousStatus = period.Status,
            NewStatus = requested,
        };
        db.EmploymentStatusEvents.Add(statusEvent);
        period.Status = requested;
        await db.SaveChangesAsync(cancellationToken);
        return new EmploymentPeriod(period.EmploymentId, period.HiredOn, period.LeftOn, requested,
            localizers.Create(typeof(Messages))["hr_employment_status_" + requested].Value, statusEvent.StatusEventId);
    }
}
