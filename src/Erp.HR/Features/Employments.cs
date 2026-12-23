using System.ComponentModel.DataAnnotations;
using Erp.HR.Data;
using Erp.HR.Errors;
using Erp.HR.Resources;
using Erp.Shared.Commands;
using Erp.Shared.Contracts.Core;
using Erp.Shared.Errors;
using Erp.Shared.Queries;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace Erp.HR.Features;

public sealed record HireRequest(
    [Required, StringLength(50)] string FirstName,
    [Required, StringLength(50)] string LastName,
    [EmailAddress, StringLength(120)] string? Email,
    [StringLength(20)] string? Phone,
    [Required] DateOnly? HiredOn);

public sealed record RehireRequest([Required] DateOnly? HiredOn);

public sealed record EmploymentSaved(int EmployeeId, int EmploymentId, string EmployeeNo, DateOnly HiredOn, string Status, string StatusLabel = "");

public sealed record SeparationChoice(int EmployeeId, string EmployeeNo, string EmployeeName,
    int EmploymentId, string Status, string StatusLabel, int StatusEventId);
public sealed record SeparationOptions(DateOnly Today, IReadOnlyList<SeparationChoice> Employees);

public sealed record RehireChoice(int EmployeeId, string EmployeeNo, string FirstName, string LastName, DateOnly LeftOn);

public sealed record EmploymentStatusEventView(int StatusEventId, int EmploymentId, string PreviousStatus,
    string NewStatus, DateTime OccurredAt, int ActorEmployeeId, string ActorEmployeeNo,
    string PreviousStatusLabel, string NewStatusLabel);

public sealed record EmploymentPeriod(int EmploymentId, DateOnly HiredOn, DateOnly? LeftOn, string Status, string StatusLabel,
    int StatusEventId, string? LeavingReason = null);

public sealed record HireEmployee(HireRequest Request) : ICreateCommand<EmploymentSaved>;

internal sealed class HireEmployeeHandler(HRDbContext db, IEmployees employees, TimeProvider time)
    : ICommandHandler<HireEmployee, EmploymentSaved>
{
    public async Task<EmploymentSaved> HandleAsync(HireEmployee command, CancellationToken cancellationToken)
    {
        var input = command.Request;
        var hiredOn = EmploymentEntry.HireDate(input.HiredOn, time);
        var person = await employees.CreateAsync(new EmployeeDetails(input.FirstName.Trim(), input.LastName.Trim(),
            input.Email?.Trim(), input.Phone?.Trim()), cancellationToken);
        return await EmploymentEntry.StartAsync(db, person.Id, person.EmployeeNo, hiredOn, cancellationToken);
    }
}

public sealed record RehireEmployee(int EmployeeId, RehireRequest Request) : ICreateCommand<EmploymentSaved>;

internal sealed class RehireEmployeeHandler(HRDbContext db, IEmployees employees, TimeProvider time)
    : ICommandHandler<RehireEmployee, EmploymentSaved>
{
    public async Task<EmploymentSaved> HandleAsync(RehireEmployee command, CancellationToken cancellationToken)
    {
        var hiredOn = EmploymentEntry.HireDate(command.Request.HiredOn, time);

        // Lock the shared employee before inspecting HR periods. A second rehire sees the first
        // after the lock is granted. Core's reactivation uses the same lock in this transaction.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT employee_id FROM core.employee WHERE employee_id = {command.EmployeeId} FOR NO KEY UPDATE",
            cancellationToken);
        var person = await db.Employees.AsNoTracking()
            .Where(e => e.EmployeeId == command.EmployeeId)
            .Select(e => new { e.EmployeeId, e.EmployeeNo, e.IsActive })
            .SingleOrDefaultAsync(cancellationToken) ?? throw new ErpException(HrErrors.EmployeeNotFound);

        if (person.IsActive || await db.Employments.AnyAsync(e => e.EmployeeId == person.EmployeeId && e.LeftOn == null, cancellationToken))
            throw new ErpException(HrErrors.NotSeparated);

        var prior = await db.Employments.AsNoTracking().Where(e => e.EmployeeId == person.EmployeeId)
            .OrderByDescending(e => e.HiredOn).Select(e => new { e.LeftOn, e.Status }).FirstOrDefaultAsync(cancellationToken);
        if (prior is not { Status: "TERMINATED" or "RETIRED", LeftOn: DateOnly left })
            throw new ErpException(HrErrors.NotSeparated);
        if (hiredOn <= left)
            throw new ErpException(HrErrors.RehireDate);

        await employees.ReactivateAsync(person.EmployeeId, cancellationToken);
        return await EmploymentEntry.StartAsync(db, person.EmployeeId, person.EmployeeNo, hiredOn, cancellationToken);
    }
}

internal static class EmploymentEntry
{
    private static readonly DateOnly EarliestHireDate = new(1950, 1, 1);

    internal static DateOnly HireDate(DateOnly? hiredOn, TimeProvider time) =>
        hiredOn is DateOnly day && day >= EarliestHireDate && day <= DateOnly.FromDateTime(time.GetLocalNow().DateTime)
            ? day
            : throw new ErpException(HrErrors.HireDate);

    internal static async Task<EmploymentSaved> StartAsync(HRDbContext db, int employeeId, string employeeNo,
        DateOnly hiredOn, CancellationToken cancellationToken)
    {
        var period = new Employment { EmployeeId = employeeId, HiredOn = hiredOn, Status = "ACTIVE" };
        db.Employments.Add(period);
        await db.SaveChangesAsync(cancellationToken);
        return new EmploymentSaved(employeeId, period.EmploymentId, employeeNo, hiredOn, period.Status);
    }
}

public sealed class EmploymentQueries(HRDbContext db, IStringLocalizerFactory localizers, TimeProvider time)
{
    public async Task<SeparationOptions> SeparationOptionsAsync(CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        var periods = await (from period in db.Employments.AsNoTracking()
            join person in db.Employees.AsNoTracking() on period.EmployeeId equals person.EmployeeId
            where period.LeftOn == null && period.HiredOn <= today &&
                (period.Status == "ACTIVE" || period.Status == "ON_LEAVE" || period.Status == "SUSPENDED")
            orderby person.LastName, person.FirstName, person.EmployeeId
            select new { person.EmployeeId, person.EmployeeNo, Name = person.FirstName + " " + person.LastName,
                period.EmploymentId, period.Status,
                EventId = period.EmploymentStatusEvents.Max(ev => (int?)ev.StatusEventId) ?? 0 })
            .ToListAsync(cancellationToken);
        var labels = localizers.Create(typeof(Messages));
        return new SeparationOptions(today, periods.Select(row => new SeparationChoice(row.EmployeeId, row.EmployeeNo,
            row.Name, row.EmploymentId, row.Status, labels["hr_employment_status_" + row.Status].Value, row.EventId)).ToArray());
    }

    public async Task<IReadOnlyList<RehireChoice>> RehireOptionsAsync(CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        return await (from person in db.Employees.AsNoTracking()
               where !person.IsActive && !db.Employments.Any(e => e.EmployeeId == person.EmployeeId && e.LeftOn == null)
               from last in db.Employments.Where(e => e.EmployeeId == person.EmployeeId)
                   .OrderByDescending(e => e.HiredOn).ThenByDescending(e => e.EmploymentId).Take(1)
               where last.LeftOn < today && (last.Status == "TERMINATED" || last.Status == "RETIRED")
               orderby person.LastName, person.FirstName, person.EmployeeId
               select new RehireChoice(person.EmployeeId, person.EmployeeNo, person.FirstName, person.LastName, last.LeftOn!.Value))
            .ToListAsync(cancellationToken);
    }

    public async Task<Paged<EmploymentStatusEventView>> StatusHistoryAsync(int employeeId, PageRequest paging,
        CancellationToken cancellationToken)
    {
        if (!await db.Employees.AnyAsync(e => e.EmployeeId == employeeId, cancellationToken))
            throw new ErpException(HrErrors.EmployeeNotFound);

        var page = await db.EmploymentStatusEvents.AsNoTracking()
            .Where(row => row.Employment.EmployeeId == employeeId)
            .OrderByDescending(row => row.OccurredAt).ThenByDescending(row => row.StatusEventId)
            .Select(row => new { row.StatusEventId, row.EmploymentId, row.PreviousStatus,
                row.NewStatus, row.OccurredAt, row.ActorEmployeeId, row.ActorEmployee.EmployeeNo })
            .ToPageAsync(paging, cancellationToken);
        var labels = localizers.Create(typeof(Messages));
        var items = page.Items.Select(row => new EmploymentStatusEventView(row.StatusEventId, row.EmploymentId,
            row.PreviousStatus, row.NewStatus, row.OccurredAt, row.ActorEmployeeId, row.EmployeeNo,
            labels["hr_employment_status_" + row.PreviousStatus].Value,
            labels["hr_employment_status_" + row.NewStatus].Value)).ToArray();
        return new Paged<EmploymentStatusEventView>(items, page.Page, page.PageSize, page.Total);
    }

    public async Task<IReadOnlyList<EmploymentPeriod>> HistoryAsync(int employeeId, CancellationToken cancellationToken)
    {
        if (!await db.Employees.AnyAsync(e => e.EmployeeId == employeeId, cancellationToken))
            throw new ErpException(HrErrors.EmployeeNotFound);

        var records = await db.Employments.AsNoTracking().Where(e => e.EmployeeId == employeeId)
            .OrderByDescending(e => e.HiredOn).ThenByDescending(e => e.EmploymentId)
            .Select(e => new { e.EmploymentId, e.HiredOn, e.LeftOn, e.Status, e.LeavingReason,
                StatusEventId = e.EmploymentStatusEvents.Max(ev => (int?)ev.StatusEventId) ?? 0 })
            .ToListAsync(cancellationToken);
        var labels = localizers.Create(typeof(Messages));
        return records.Select(e => new EmploymentPeriod(e.EmploymentId, e.HiredOn, e.LeftOn, e.Status,
            labels["hr_employment_status_" + e.Status].Value, e.StatusEventId, e.LeftOn.HasValue ? e.LeavingReason : null)).ToArray();
    }
}
