using Erp.Core.Features.ClosedPeriods;
using Erp.Shared.Commands;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Core.Controllers;

/// <summary>
/// The closed-period date (CORE-7): no receipt, shipment, payment, stock count or other posting can be dated on or
/// before it. Anyone signed in reads it; Admins move it forward.
/// </summary>
[ApiController]
[Route("api/closed-period")]
public sealed class ClosedPeriodController(ICommandRunner commands, ClosedPeriodQueries queries) : ControllerBase
{
    /// <summary>
    /// The last closed day, empty until an Admin first closes a period, the last day that can be closed now, and every
    /// move, the latest first.
    /// </summary>
    [HttpGet]
    public Task<ClosedPeriodDetails> Get(CancellationToken cancellationToken) => queries.GetAsync(cancellationToken);

    /// <summary>
    /// Closes every day up to and including closedThrough. It only moves forward: setting the day already closed changes
    /// nothing. Postings that are committing finish first; any posting after that dated on or before it is 409
    /// posting_period_closed. 400 closed_period_not_past (today or later), 409 closed_period_backwards.
    /// </summary>
    [HttpPut]
    [Authorize(Policy = ErpPolicies.Admin)]
    public Task<ClosedPeriodDetails> Close(ClosedPeriodRequest body, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new CloseThrough(body), cancellationToken);
}
