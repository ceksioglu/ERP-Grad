using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Erp.Core.Data;
using Erp.Core.Errors;
using Erp.Shared.Commands;
using Erp.Shared.Errors;
using Erp.Shared.Rules;
using Erp.Shared.Users;
using Microsoft.EntityFrameworkCore;

namespace Erp.Core.Features.ClosedPeriods;

/// <summary>
/// The closed-period date (CORE-7, P-9): nothing can be posted on or before it, so what was reported for a closed period
/// doesn't change afterwards.
/// </summary>
/// <param name="ClosedThrough">The last closed day, or empty until an Admin first closes a period.</param>
/// <param name="LatestClosableDay">The last day that can be closed now: yesterday, by the server's calendar.</param>
/// <param name="Moves">Every time an Admin moved it, the latest first.</param>
public sealed record ClosedPeriodDetails(DateOnly? ClosedThrough, DateOnly LatestClosableDay, IReadOnlyList<ClosedPeriodMove> Moves);

/// <summary>One move of the closed-period date.</summary>
/// <param name="ClosedThrough">The last closed day it set.</param>
/// <param name="ClosedById">The Admin's employee.</param>
/// <param name="ClosedByNo">That employee's number.</param>
/// <param name="ClosedByName">That employee's name.</param>
/// <param name="ClosedAt">When.</param>
public sealed record ClosedPeriodMove(DateOnly ClosedThrough, int ClosedById, string ClosedByNo, string ClosedByName, DateTime ClosedAt);

/// <param name="ClosedThrough">The last day to close: before today, and not before the day already closed.</param>
public sealed record ClosedPeriodRequest([Required] DateOnly? ClosedThrough);

/// <summary>Moves the closed-period date forward. Setting the day already closed changes nothing.</summary>
public sealed record CloseThrough(ClosedPeriodRequest Period) : ICommand<ClosedPeriodDetails>;

internal sealed class ClosedPeriodHandlers(CoreDbContext core, ClosedPeriodQueries queries, ICurrentUser user)
    : ICommandHandler<CloseThrough, ClosedPeriodDetails>
{
    public async Task<ClosedPeriodDetails> HandleAsync(CloseThrough command, CancellationToken cancellationToken)
    {
        var closedThrough = command.Period.ClosedThrough!.Value;
        if (closedThrough > queries.LatestClosableDay)
        {
            throw new ErpException(CoreErrors.ClosedPeriodNotPast, Day(closedThrough)); // today's postings, reversals among them, stay open
        }
        // Exclusive: waits for postings that are committing, and holds new ones back until the new date is in force.
        await core.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext({ClosedPeriodLock.Name}))", cancellationToken);
        var current = await core.ClosedPeriods.MaxAsync(period => (DateOnly?)period.ClosedThrough, cancellationToken);
        if (closedThrough < current)
        {
            throw new ErpException(CoreErrors.ClosedPeriodBackwards, Day(closedThrough), Day(current.Value));
        }
        if (closedThrough != current) // the same day again changes nothing
        {
            core.ClosedPeriods.Add(new ClosedPeriod { ClosedThrough = closedThrough, ClosedBy = user.EmployeeId });
            await core.SaveChangesAsync(cancellationToken);
        }
        return await queries.GetAsync(cancellationToken);
    }

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

public sealed class ClosedPeriodQueries(CoreDbContext core, TimeProvider time)
{
    /// <summary>The day before today, in the server's time zone like every posting date.</summary>
    internal DateOnly LatestClosableDay => DateOnly.FromDateTime(time.GetLocalNow().DateTime).AddDays(-1);

    /// <summary>The closed-period date and its moves, the latest first.</summary>
    public async Task<ClosedPeriodDetails> GetAsync(CancellationToken cancellationToken)
    {
        var moves = await core.ClosedPeriods.AsNoTracking()
            .OrderByDescending(period => period.ClosedThrough)
            .Select(period => new ClosedPeriodMove(
                period.ClosedThrough, period.ClosedBy, period.ClosedByNavigation.EmployeeNo,
                period.ClosedByNavigation.FirstName + " " + period.ClosedByNavigation.LastName, period.ClosedAt))
            .ToListAsync(cancellationToken);
        return new ClosedPeriodDetails(moves.Count == 0 ? null : moves[0].ClosedThrough, LatestClosableDay, moves);
    }
}
