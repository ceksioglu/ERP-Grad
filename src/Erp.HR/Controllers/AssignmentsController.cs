using Erp.HR.Features;
using Erp.Shared.Commands;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.HR.Controllers;

[ApiController]
[Authorize(Policy = ErpPolicies.WriteHR)]
[Route("api/hr/assignments")]
public sealed class AssignmentsController(ICommandRunner commands, AssignmentQueries queries) : ControllerBase
{
    /// <summary>Active assignment choices, supervisors covering the start date, and employee history choices.</summary>
    [HttpGet("options")]
    public Task<AssignmentOptions> Options([FromQuery] DateOnly? startsOn, CancellationToken ct) => queries.OptionsAsync(startsOn, ct);

    /// <summary>Assignment history for one employee, including closed periods and their supervisors.</summary>
    [HttpGet("history/{employeeId:int}")]
    public Task<IReadOnlyList<AssignmentHistoryRow>> History(int employeeId, CancellationToken ct) => queries.HistoryAsync(employeeId, ct);

    /// <summary>Assigns an active employee and closes their previous assignment on the preceding day.</summary>
    [HttpPost]
    [RequiresIdempotencyKey]
    public async Task<ActionResult<AssignmentSaved>> Create(AssignmentRequest input, CancellationToken ct)
    {
        var saved = await commands.ExecuteAsync(new SaveAssignment(input), ct);
        return CreatedAtAction(nameof(History), new { employeeId = saved.EmployeeId }, saved);
    }
}
