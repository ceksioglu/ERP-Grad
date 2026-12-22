using Erp.Inventory.Features.Stock;
using Erp.Shared.Commands;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Inventory.Controllers;

/// <summary>
/// Stock balances and movements, which anyone signed in reads, and stock counts, which Admin, Production and
/// Purchasing record. Every other stock change comes from a cycle's document (receipt, shipment, issue, ...).
/// </summary>
[ApiController]
[Route("api/stock")]
public sealed class StockController(ICommandRunner commands, StockQueries queries) : ControllerBase
{
    /// <summary>
    /// What each location holds, by location then item. With onDate, as it was at the end of that day.
    /// Zero balances only with includeZero=true.
    /// </summary>
    [HttpGet("balances")]
    public Task<Paged<StockBalanceRow>> Balances(
        [FromQuery] PageRequest paging, CancellationToken cancellationToken,
        int? locationId = null, int? itemId = null, string? categoryCode = null, DateOnly? onDate = null, bool includeZero = false) =>
        queries.BalancesAsync(locationId, itemId, categoryCode, onDate, includeZero, paging, cancellationToken);

    /// <summary>Stock movements, newest first. Filter by item, location, type (such as SALE_ISSUE) and days, from and to included.</summary>
    [HttpGet("movements")]
    public Task<Paged<MovementDetails>> Movements(
        [FromQuery] PageRequest paging, CancellationToken cancellationToken,
        int? itemId = null, int? locationId = null, string? movementType = null, DateOnly? from = null, DateOnly? to = null) =>
        queries.MovementsAsync(itemId, locationId, movementType, from, to, paging, cancellationToken);

    /// <summary>One movement. 404 movement_not_found.</summary>
    [HttpGet("movements/{id:int}")]
    public Task<MovementDetails> Movement(int id, CancellationToken cancellationToken) => queries.MovementAsync(id, cancellationToken);

    /// <summary>Active items whose stock, over all locations, is below their reorder level.</summary>
    [HttpGet("below-reorder")]
    public Task<Paged<BelowReorderRow>> BelowReorder([FromQuery] PageRequest paging, CancellationToken cancellationToken) =>
        queries.BelowReorderAsync(paging, cancellationToken);

    /// <summary>
    /// Records a stock count. The difference from the balance on that day is posted as ADJUSTMENT_IN (surplus) or
    /// ADJUSTMENT_OUT (shortage); nothing is posted if the count matches. 409 location_inactive,
    /// 409 item_has_serial_numbers (CORE-11), 409 stock_negative_on_date (a backdated shortage that later movements
    /// needed), 400 posting_date_in_future, 400 fractional_quantity.
    /// </summary>
    [HttpPost("adjustments")]
    [Authorize(Policy = ErpPolicies.WriteInventory)]
    [RequiresIdempotencyKey]
    public Task<StockCountResult> Count(StockCountRequest body, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new CountStock(body.LocationId!.Value, body.ItemId!.Value, body.CountedQuantity!.Value, body.CountedOn, body.Reason!), cancellationToken);

    /// <summary>
    /// Takes back a stock count adjustment with a reversal dated today. 409 not_an_adjustment (correct a document's
    /// movement through the document), 409 item_has_serial_numbers (CORE-11), 409 movement_already_reversed,
    /// 409 insufficient_stock.
    /// </summary>
    [HttpPost("adjustments/{id:int}/reverse")]
    [Authorize(Policy = ErpPolicies.WriteInventory)]
    [RequiresIdempotencyKey]
    public async Task<ActionResult<MovementDetails>> ReverseAdjustment(int id, ReasonRequest body, CancellationToken cancellationToken)
    {
        var reversal = await commands.ExecuteAsync(new ReverseAdjustment(id, body.Reason!), cancellationToken);
        return CreatedAtAction(nameof(Movement), new { id = reversal.MovementId }, reversal);
    }
}
