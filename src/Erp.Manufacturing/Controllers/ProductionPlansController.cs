using System.ComponentModel.DataAnnotations;
using Erp.Manufacturing.Features.Plans;
using Erp.Shared.Commands;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Manufacturing.Controllers;

/// <summary>
/// Production plans: what to make in a period, for customer orders or for stock. Anyone signed in reads them;
/// Production and Admins write. Only drafts change.
/// </summary>
[ApiController]
[Route("api/production-plans")]
public sealed class ProductionPlansController(ICommandRunner commands, PlanQueries queries) : ControllerBase
{
    /// <summary>Plans, the latest period first.</summary>
    /// <param name="paging">Which page.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <param name="status">Only DRAFT, APPROVED or CLOSED ones.</param>
    [HttpGet]
    public Task<Paged<PlanSummary>> List(
        [FromQuery] PageRequest paging, CancellationToken cancellationToken, [AllowedValues(null, "DRAFT", "APPROVED", "CLOSED")] string? status = null) =>
        queries.ListAsync(status, paging, cancellationToken);

    /// <summary>
    /// Customer order lines a plan line can make goods for: confirmed orders with quantity left to plan, for active items
    /// the company makes. The oldest order first. search matches part of the order number or of the item's code or name;
    /// itemId keeps one item's lines.
    /// </summary>
    /// <param name="paging">Which page.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <param name="search">Part of the order number, or of the item's code or name.</param>
    /// <param name="itemId">Only this item's lines.</param>
    [HttpGet("order-lines")]
    public Task<Paged<OrderLineToPlan>> OrderLines(
        [FromQuery] PageRequest paging, CancellationToken cancellationToken, string? search = null, int? itemId = null) =>
        queries.OrderLinesToPlanAsync(search, itemId, paging, cancellationToken);

    /// <summary>One plan with its lines. 404 plan_not_found.</summary>
    [HttpGet("{id:int}")]
    public Task<PlanDetails> Get(int id, CancellationToken cancellationToken) => queries.GetAsync(id, cancellationToken);

    /// <summary>
    /// The plan's material requirements through every BOM level. For a draft, a preview of what approving it now would
    /// do, including the sub-assembly lines it would add, or the 409 approval would give. Once approved, what approval
    /// saved, with the stock it saw. 404 plan_not_found.
    /// </summary>
    [HttpGet("{id:int}/requirements")]
    public Task<PlanRequirements> Requirements(int id, CancellationToken cancellationToken) => queries.RequirementsAsync(id, cancellationToken);

    /// <summary>Starts a draft plan; its number (PP-2026-0001, …) is given out. 400 invalid_plan_period or date_too_early (before 2000).</summary>
    [HttpPost]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    public async Task<ActionResult<PlanDetails>> Create(PlanRequest body, CancellationToken cancellationToken)
    {
        var plan = await commands.ExecuteAsync(new CreatePlan(body), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = plan.PlanId }, plan);
    }

    /// <summary>
    /// Renames a draft or changes its period. 400 invalid_plan_period or date_too_early; 409 plan_not_draft, or
    /// plan_line_outside_period when a line would fall outside the new period (MFG-5).
    /// </summary>
    [HttpPut("{id:int}")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    public Task<PlanDetails> Update(int id, PlanRequest body, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new UpdatePlan(id, body), cancellationToken);

    /// <summary>Deletes a draft and its lines, giving back their customer orders' planned quantities. 409 plan_not_draft.</summary>
    [HttpDelete("{id:int}")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        await commands.ExecuteAsync(new DeletePlan(id), cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Adds a line to a draft. For a customer order line, its quantity counts toward the order line's planned
    /// quantity right away (MFG-8). 400 unknown_item, unknown_sales_order_line, invalid_plan_line_dates,
    /// fractional_quantity (CORE-6) or quantity_too_precise; 409 plan_not_draft, plan_line_outside_period (MFG-5), item_inactive or
    /// item_not_manufacturable (MFG-1), plan_line_item_mismatch (MFG-6), sales_order_not_confirmed or
    /// plan_line_before_order (MFG-7), or Sales' error when the order line would be planned above its quantity (MFG-8).
    /// </summary>
    [HttpPost("{id:int}/lines")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    [RequiresIdempotencyKey] // adds to the order line's planned quantity, a running total
    public async Task<ActionResult<PlanDetails>> AddLine(int id, PlanLineRequest body, CancellationToken cancellationToken)
    {
        var plan = await commands.ExecuteAsync(new AddPlanLine(id, body), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id }, plan);
    }

    /// <summary>
    /// Changes a draft's line; the customer order lines' planned quantities move with it. Same errors as adding one,
    /// and 404 plan_line_not_found. Sending the same change again changes nothing.
    /// </summary>
    [HttpPut("{id:int}/lines/{lineId:int}")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    public Task<PlanDetails> ChangeLine(int id, int lineId, PlanLineRequest body, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new ChangePlanLine(id, lineId, body), cancellationToken);

    /// <summary>
    /// Approves a draft; the signed-in employee is its approver. Adds lines for the sub-assemblies it's short of, saves
    /// its requirements and the stock on hand, and asks Purchasing for one requisition for what it has to buy (MFG-23).
    /// 409 plan_not_draft, plan_has_no_lines, no_bom_in_effect, no_approved_routing, sub_assembly_before_period (MFG-5),
    /// shortage_cannot_be_supplied, item_inactive or item_not_manufacturable (MFG-1).
    /// </summary>
    [HttpPost("{id:int}/approve")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    [RequiresIdempotencyKey] // a status change
    public Task<PlanDetails> Approve(int id, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new ApprovePlan(id), cancellationToken);

    /// <summary>
    /// Closes an approved plan: it takes no new production orders, and its orders no more receipts. What its lines planned
    /// for customer order lines but its orders didn't receive goes back to those order lines (MFG-8), and its purchase
    /// requisition is withdrawn if Purchasing hasn't approved it yet (MFG-23). 409 plan_not_approved, or
    /// plan_has_open_orders while one is unfinished.
    /// </summary>
    [HttpPost("{id:int}/close")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    [RequiresIdempotencyKey] // a status change
    public Task<PlanDetails> Close(int id, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new ClosePlan(id), cancellationToken);

    /// <summary>Removes a line from a draft, giving back its customer order's planned quantity. 404 plan_line_not_found, 409 plan_not_draft.</summary>
    [HttpDelete("{id:int}/lines/{lineId:int}")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    public Task<PlanDetails> RemoveLine(int id, int lineId, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new RemovePlanLine(id, lineId), cancellationToken);
}
