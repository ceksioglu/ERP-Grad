using System.ComponentModel.DataAnnotations;
using Erp.Manufacturing.Features.Boms;
using Erp.Shared.Commands;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Erp.Manufacturing.Controllers;

/// <summary>
/// Bills of materials: what goes into making an item. Anyone signed in reads them; Production and Admins write.
/// Only drafts change; an approved BOM gets a new revision instead (MFG-4).
/// </summary>
[ApiController]
[Route("api/boms")]
public sealed class BomsController(ICommandRunner commands, BomQueries queries) : ControllerBase
{
    /// <summary>BOMs by item code and revision.</summary>
    /// <param name="paging">Which page.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <param name="itemId">Only the BOMs that make this item.</param>
    /// <param name="status">Only DRAFT, APPROVED or OBSOLETE ones.</param>
    /// <param name="effectiveOn">Only the ones in effect on this day; add status=APPROVED for the one production would use.</param>
    [HttpGet]
    public Task<Paged<BomSummary>> List(
        [FromQuery] PageRequest paging, CancellationToken cancellationToken,
        int? itemId = null, [AllowedValues(null, "DRAFT", "APPROVED", "OBSOLETE")] string? status = null, DateOnly? effectiveOn = null) =>
        queries.ListAsync(itemId, status, effectiveOn, paging, cancellationToken);

    /// <summary>One BOM with its lines. 404 bom_not_found.</summary>
    [HttpGet("{id:int}")]
    public Task<BomDetails> Get(int id, CancellationToken cancellationToken) => queries.GetAsync(id, cancellationToken);

    /// <summary>
    /// Starts a draft BOM as the item's next revision (A, B, …). 400 unknown_item, invalid_bom_dates or
    /// date_too_early (before 2000); 409 item_inactive or item_not_manufacturable (MFG-1).
    /// </summary>
    [HttpPost]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    public async Task<ActionResult<BomDetails>> Create(NewBomRequest body, CancellationToken cancellationToken)
    {
        var bom = await commands.ExecuteAsync(new CreateBom(body.ItemId!.Value, body.BaseQuantity ?? 1, body.EffectiveFrom, body.EffectiveTo), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = bom.BomId }, bom);
    }

    /// <summary>
    /// Copies a BOM's lines into a new draft: the item's next revision, to change an approved BOM (MFG-4).
    /// 400 invalid_bom_dates or date_too_early; 404 bom_not_found; 409 bom_cycle when it brings back an obsolete
    /// revision's lines that would close a cycle (MFG-2).
    /// </summary>
    [HttpPost("{id:int}/revisions")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    public async Task<ActionResult<BomDetails>> NewRevision(
        int id, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RevisionRequest? body, CancellationToken cancellationToken)
    {
        var bom = await commands.ExecuteAsync(new CopyBom(id, body?.EffectiveFrom, body?.EffectiveTo), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = bom.BomId }, bom);
    }

    /// <summary>
    /// Changes a draft's base quantity and dates. 400 invalid_bom_dates or date_too_early; 404 bom_not_found; 409
    /// bom_not_draft (MFG-4).
    /// </summary>
    [HttpPut("{id:int}")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    public Task<BomDetails> Update(int id, BomRequest body, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new UpdateBom(id, body.BaseQuantity, body.EffectiveFrom!.Value, body.EffectiveTo), cancellationToken);

    /// <summary>Deletes a draft and its lines. Approved BOMs are made obsolete instead. 409 bom_not_draft.</summary>
    [HttpDelete("{id:int}")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        await commands.ExecuteAsync(new DeleteBom(id), cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Adds a component to a draft. 409 bom_not_draft (MFG-4), item_inactive or component_not_consumable (MFG-1),
    /// bom_cycle (MFG-2) or bom_component_duplicate.
    /// </summary>
    [HttpPost("{id:int}/lines")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    public async Task<ActionResult<BomDetails>> AddLine(int id, BomLineRequest body, CancellationToken cancellationToken)
    {
        var bom = await commands.ExecuteAsync(new AddBomLine(id, body.ComponentItemId!.Value, body.QuantityPer, body.ScrapPercent), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id }, bom);
    }

    /// <summary>Changes a draft's line. Same errors as adding one, and 404 bom_line_not_found.</summary>
    [HttpPut("{id:int}/lines/{lineId:int}")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    public Task<BomDetails> ChangeLine(int id, int lineId, BomLineRequest body, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new ChangeBomLine(id, lineId, body.ComponentItemId!.Value, body.QuantityPer, body.ScrapPercent), cancellationToken);

    /// <summary>Removes a line from a draft. 404 bom_line_not_found, 409 bom_not_draft.</summary>
    [HttpDelete("{id:int}/lines/{lineId:int}")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    public Task<BomDetails> RemoveLine(int id, int lineId, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new RemoveBomLine(id, lineId), cancellationToken);

    /// <summary>
    /// Approves a draft; the signed-in employee is its approver. An earlier approved revision of the item ends the day
    /// before this one starts (MFG-3). 409 bom_not_draft, bom_has_no_lines, item_inactive, item_not_manufacturable or
    /// component_not_consumable (MFG-1), bom_overlap when an approved revision starts on or after it, or bom_in_use when
    /// an unfinished production order starting later still needs the earlier revision, or bom_needed_by_plan when an
    /// approved plan's line starting later still has quantity to order (MFG-9).
    /// </summary>
    [HttpPost("{id:int}/approve")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    [RequiresIdempotencyKey] // a status change
    public Task<BomDetails> Approve(int id, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new ApproveBom(id), cancellationToken);

    /// <summary>
    /// Takes an approved BOM out of use: it becomes OBSOLETE. 409 bom_not_approved, bom_in_use while an unfinished
    /// production order uses it, or bom_needed_by_plan while an approved plan still has to make its item with it (MFG-9).
    /// </summary>
    [HttpPost("{id:int}/obsolete")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    [RequiresIdempotencyKey] // a status change
    public Task<BomDetails> MakeObsolete(int id, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new ObsoleteBom(id), cancellationToken);
}
