using System.ComponentModel.DataAnnotations;
using Erp.Manufacturing.Features.Routings;
using Erp.Shared.Commands;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Manufacturing.Controllers;

/// <summary>
/// Routings: the steps that make an item, and where they're done. Anyone signed in reads them; Production and Admins
/// write. Only drafts change; an approved routing gets a new revision instead, and an item has at most one approved
/// routing.
/// </summary>
[ApiController]
[Route("api/routings")]
public sealed class RoutingsController(ICommandRunner commands, RoutingQueries queries) : ControllerBase
{
    /// <summary>Routings by item code and revision.</summary>
    /// <param name="paging">Which page.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <param name="itemId">Only the routings that make this item.</param>
    /// <param name="status">Only DRAFT, APPROVED or OBSOLETE ones. APPROVED gives the one production uses.</param>
    [HttpGet]
    public Task<Paged<RoutingSummary>> List(
        [FromQuery] PageRequest paging, CancellationToken cancellationToken,
        int? itemId = null, [AllowedValues(null, "DRAFT", "APPROVED", "OBSOLETE")] string? status = null) =>
        queries.ListAsync(itemId, status, paging, cancellationToken);

    /// <summary>One routing with its operations. 404 routing_not_found.</summary>
    [HttpGet("{id:int}")]
    public Task<RoutingDetails> Get(int id, CancellationToken cancellationToken) => queries.GetAsync(id, cancellationToken);

    /// <summary>Starts a draft routing as the item's next revision. 400 unknown_item; 409 item_inactive or item_not_manufacturable (MFG-1).</summary>
    [HttpPost]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    public async Task<ActionResult<RoutingDetails>> Create(NewRoutingRequest body, CancellationToken cancellationToken)
    {
        var routing = await commands.ExecuteAsync(new CreateRouting(body.ItemId!.Value), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = routing.RoutingId }, routing);
    }

    /// <summary>
    /// Copies a routing's operations into a new draft: the item's next revision, to change an approved routing.
    /// 404 routing_not_found; 409 work_center_inactive when an operation's work centre has been retired.
    /// </summary>
    [HttpPost("{id:int}/revisions")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    public async Task<ActionResult<RoutingDetails>> NewRevision(int id, CancellationToken cancellationToken)
    {
        var routing = await commands.ExecuteAsync(new CopyRouting(id), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = routing.RoutingId }, routing);
    }

    /// <summary>Deletes a draft and its operations. Approved routings are made obsolete instead. 409 routing_not_draft.</summary>
    [HttpDelete("{id:int}")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        await commands.ExecuteAsync(new DeleteRouting(id), cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Adds a step to a draft. 400 unknown_work_center; 409 routing_not_draft, work_center_inactive or operation_no_taken.
    /// </summary>
    [HttpPost("{id:int}/operations")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    public async Task<ActionResult<RoutingDetails>> AddOperation(int id, OperationRequest body, CancellationToken cancellationToken)
    {
        var routing = await commands.ExecuteAsync(new AddOperation(id, body), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id }, routing);
    }

    /// <summary>Changes a draft's step. Same errors as adding one, and 404 operation_not_found.</summary>
    [HttpPut("{id:int}/operations/{operationId:int}")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    public Task<RoutingDetails> ChangeOperation(int id, int operationId, OperationRequest body, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new ChangeOperation(id, operationId, body), cancellationToken);

    /// <summary>Removes a step from a draft. 404 operation_not_found, 409 routing_not_draft.</summary>
    [HttpDelete("{id:int}/operations/{operationId:int}")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    public Task<RoutingDetails> RemoveOperation(int id, int operationId, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new RemoveOperation(id, operationId), cancellationToken);

    /// <summary>
    /// Approves a draft. The item's earlier approved routing becomes obsolete; production orders that use it keep the
    /// operations they copied (MFG-9). 409 routing_not_draft, routing_has_no_operations, work_center_inactive,
    /// item_inactive or item_not_manufacturable (MFG-1).
    /// </summary>
    [HttpPost("{id:int}/approve")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    [RequiresIdempotencyKey] // a status change
    public Task<RoutingDetails> Approve(int id, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new ApproveRouting(id), cancellationToken);

    /// <summary>
    /// Takes an approved routing out of use: it becomes OBSOLETE, and no new production order can use it. Orders that
    /// use it keep the operations they copied (MFG-9). 409 routing_not_approved.
    /// </summary>
    [HttpPost("{id:int}/obsolete")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    [RequiresIdempotencyKey] // a status change
    public Task<RoutingDetails> MakeObsolete(int id, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new ObsoleteRouting(id), cancellationToken);
}
