using Erp.HR.Features;
using Erp.HR.Resources;
using Erp.Shared.Commands;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace Erp.HR.Controllers;

[ApiController]
[Authorize(Policy = ErpPolicies.WriteHR)]
[Route("api/hr/employments")]
public sealed class EmploymentsController(ICommandRunner commands, EmploymentQueries queries, IStringLocalizerFactory localizers) : ControllerBase
{
    private EmploymentSaved WithStatusLabel(EmploymentSaved saved) =>
        saved with { StatusLabel = localizers.Create(typeof(Messages))["hr_employment_status_" + saved.Status].Value };

    /// <summary>Creates a Core employee and their first active employment period.</summary>
    [HttpPost]
    [RequiresIdempotencyKey]
    public async Task<ActionResult<EmploymentSaved>> Hire(HireRequest input, CancellationToken cancellationToken)
    {
        var saved = await commands.ExecuteAsync(new HireEmployee(input), cancellationToken);
        return CreatedAtAction(nameof(History), new { employeeId = saved.EmployeeId }, WithStatusLabel(saved));
    }

    /// <summary>Current open employment periods that may be selected for a departure.</summary>
    [HttpGet("separation-options")]
    public Task<SeparationOptions> SeparationOptions(CancellationToken cancellationToken) =>
        queries.SeparationOptionsAsync(cancellationToken);

    /// <summary>Records the employee's permanent departure on the current server date.</summary>
    [HttpPost("{employeeId:int}/separation")]
    [RequiresIdempotencyKey]
    public async Task<SeparationSaved> Separate(int employeeId, SeparationRequest input, CancellationToken cancellationToken)
    {
        var saved = await commands.ExecuteAsync(new SeparateEmployee(employeeId, input), cancellationToken);
        return saved with { StatusLabel = localizers.Create(typeof(Messages))["hr_employment_status_" + saved.Status].Value };
    }

    /// <summary>Starts a new active period for a separated employee, preserving their identity and history.</summary>
    [HttpPost("{employeeId:int}/rehire")]
    [RequiresIdempotencyKey]
    public async Task<ActionResult<EmploymentSaved>> Rehire(int employeeId, RehireRequest input, CancellationToken cancellationToken)
    {
        var saved = await commands.ExecuteAsync(new RehireEmployee(employeeId, input), cancellationToken);
        return CreatedAtAction(nameof(History), new { employeeId = saved.EmployeeId }, WithStatusLabel(saved));
    }

    /// <summary>Lists former employees eligible for the rehire form, without contact details.</summary>
    [HttpGet("rehire-options")]
    public Task<IReadOnlyList<RehireChoice>> RehireOptions(CancellationToken cancellationToken) =>
        queries.RehireOptionsAsync(cancellationToken);

    /// <summary>Puts an active employee on leave or suspension, or returns them to active work.</summary>
    [HttpPost("{employeeId:int}/status")]
    [RequiresIdempotencyKey]
    public Task<EmploymentPeriod> ChangeStatus(int employeeId, EmploymentStatusRequest input, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new ChangeEmploymentStatus(employeeId, input), cancellationToken);

    /// <summary>Lists recorded temporary employment status changes for an employee, newest first.</summary>
    [HttpGet("{employeeId:int}/status-history")]
    public Task<Paged<EmploymentStatusEventView>> StatusHistory(int employeeId, [FromQuery] PageRequest paging,
        CancellationToken cancellationToken) => queries.StatusHistoryAsync(employeeId, paging, cancellationToken);

    /// <summary>Lists employment periods for one employee, including closed periods.</summary>
    [HttpGet("{employeeId:int}/history")]
    public Task<IReadOnlyList<EmploymentPeriod>> History(int employeeId, CancellationToken cancellationToken) =>
        queries.HistoryAsync(employeeId, cancellationToken);
}
