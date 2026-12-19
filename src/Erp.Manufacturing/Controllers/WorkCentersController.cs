using Erp.Manufacturing.Features.WorkCenters;
using Erp.Shared.Commands;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Manufacturing.Controllers;

/// <summary>Work centres, where routing operations are done. Anyone signed in reads them; Production and Admins manage them.</summary>
[ApiController]
[Route("api/work-centers")]
public sealed class WorkCentersController(ICommandRunner commands, WorkCenterQueries queries) : ControllerBase
{
    /// <summary>Work centres by code. Retired ones only with includeInactive=true.</summary>
    /// <param name="paging">Which page.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <param name="departmentId">Only the work centres of this department.</param>
    /// <param name="includeInactive">Include retired work centres.</param>
    [HttpGet]
    public Task<Paged<WorkCenterDetails>> List(
        [FromQuery] PageRequest paging, CancellationToken cancellationToken, int? departmentId = null, bool includeInactive = false) =>
        queries.ListAsync(departmentId, includeInactive, paging, cancellationToken);

    /// <summary>One work centre. 404 work_center_not_found.</summary>
    [HttpGet("{id:int}")]
    public Task<WorkCenterDetails> Get(int id, CancellationToken cancellationToken) => queries.GetAsync(id, cancellationToken);

    /// <summary>Adds a work centre. 400 unknown_department; 409 work_center_code_taken or department_inactive.</summary>
    [HttpPost]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    public async Task<ActionResult<WorkCenterDetails>> Create(WorkCenterRequest body, CancellationToken cancellationToken)
    {
        var workCenter = await commands.ExecuteAsync(new CreateWorkCenter(body), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = workCenter.WorkCenterId }, workCenter);
    }

    /// <summary>Changes a work centre's code, name, department, capacity and rate. 404 work_center_not_found, 409 work_center_code_taken.</summary>
    [HttpPut("{id:int}")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    public Task<WorkCenterDetails> Update(int id, WorkCenterRequest body, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new UpdateWorkCenter(id, body), cancellationToken);

    /// <summary>Retires a work centre: new operations can't use it. 409 work_center_in_use while a draft or approved routing uses it.</summary>
    [HttpPost("{id:int}/deactivate")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    public Task<WorkCenterDetails> Deactivate(int id, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new SetWorkCenterActive(id, false), cancellationToken);

    /// <summary>Brings a retired work centre back into use.</summary>
    [HttpPost("{id:int}/activate")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    public Task<WorkCenterDetails> Activate(int id, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new SetWorkCenterActive(id, true), cancellationToken);
}
