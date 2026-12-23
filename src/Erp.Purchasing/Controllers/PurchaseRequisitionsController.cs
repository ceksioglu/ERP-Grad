using Erp.Purchasing.Features.Requisitions;
using Erp.Shared.Commands;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Purchasing.Controllers;

/// <summary>Purchase requisitions: what a department needs bought. Anyone signed in reads them; Purchasing and Admin write.</summary>
[ApiController]
[Route("api/purchase-requisitions")]
public sealed class PurchaseRequisitionsController(ICommandRunner commands, RequisitionQueries queries) : ControllerBase
{
    /// <summary>
    /// Requisitions, newest first, optionally with one status (DRAFT, SUBMITTED, APPROVED, REJECTED, CLOSED, CANCELLED) or
    /// for one production plan.
    /// </summary>
    [HttpGet]
    public Task<Paged<RequisitionSummary>> List([FromQuery] PageRequest paging, CancellationToken cancellationToken, string? status = null, int? productionPlanId = null) =>
        queries.ListAsync(status, productionPlanId, paging, cancellationToken);

    /// <summary>One requisition with its lines. 404 requisition_not_found.</summary>
    [HttpGet("{id:int}")]
    public Task<RequisitionDetails> Get(int id, CancellationToken cancellationToken) => queries.GetAsync(id, cancellationToken);

    /// <summary>
    /// A new DRAFT requisition, requested today by the caller. 409 purchasing_item_inactive or item_not_purchasable
    /// (PUR-1), 409 purchasing_department_inactive, 400 requisition_dates_invalid, 400 fractional_quantity.
    /// </summary>
    [HttpPost]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    public async Task<ActionResult<RequisitionDetails>> Create(RequisitionRequest body, CancellationToken cancellationToken)
    {
        var requisition = await commands.ExecuteAsync(
            new CreateRequisition(body.DepartmentId!.Value, body.RequiredBy!.Value, body.Priority ?? "MEDIUM", body.Notes, body.Lines ?? []),
            cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = requisition.RequisitionId }, requisition);
    }

    /// <summary>Adds a line to a draft. 409 requisition_not_draft, and the item checks of Create.</summary>
    [HttpPost("{id:int}/lines")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    public async Task<ActionResult<RequisitionDetails>> AddLine(int id, RequisitionLineRequest body, CancellationToken cancellationToken)
    {
        var requisition = await commands.ExecuteAsync(new AddRequisitionLine(id, body), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id }, requisition);
    }

    /// <summary>Removes a line from a draft. 409 requisition_not_draft, 404 requisition_line_not_found.</summary>
    [HttpDelete("{id:int}/lines/{lineId:int}")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    public Task<RequisitionDetails> RemoveLine(int id, int lineId, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new RemoveRequisitionLine(id, lineId), cancellationToken);

    /// <summary>Sends a draft for approval. 409 requisition_not_draft, 409 requisition_empty.</summary>
    [HttpPost("{id:int}/submit")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    [RequiresIdempotencyKey]
    public Task<RequisitionDetails> Submit(int id, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new ChangeRequisitionStatus(id, RequisitionAction.Submit), cancellationToken);

    /// <summary>Approves a submitted requisition, with the caller as approver (PUR-3). 409 requisition_not_submitted.</summary>
    [HttpPost("{id:int}/approve")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    [RequiresIdempotencyKey]
    public Task<RequisitionDetails> Approve(int id, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new ChangeRequisitionStatus(id, RequisitionAction.Approve), cancellationToken);

    /// <summary>Rejects a submitted requisition. 409 requisition_not_submitted.</summary>
    [HttpPost("{id:int}/reject")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    [RequiresIdempotencyKey]
    public Task<RequisitionDetails> Reject(int id, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new ChangeRequisitionStatus(id, RequisitionAction.Reject), cancellationToken);

    /// <summary>Cancels a draft or submitted requisition. 409 requisition_cannot_be_cancelled.</summary>
    [HttpPost("{id:int}/cancel")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    [RequiresIdempotencyKey]
    public Task<RequisitionDetails> Cancel(int id, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new ChangeRequisitionStatus(id, RequisitionAction.Cancel), cancellationToken);
}
