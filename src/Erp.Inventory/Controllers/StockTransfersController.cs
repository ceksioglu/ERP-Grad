using Erp.Inventory.Features.Stock;
using Erp.Inventory.Features.Transfers;
using Erp.Shared.Commands;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Inventory.Controllers;

/// <summary>Moving stock between locations. Anyone signed in reads transfers; Admin, Production and Purchasing make them.</summary>
[ApiController]
[Route("api/stock/transfers")]
public sealed class StockTransfersController(ICommandRunner commands, TransferQueries queries) : ControllerBase
{
    /// <summary>Transfers, newest first, optionally for one item or touching one location.</summary>
    [HttpGet]
    public Task<Paged<TransferDetails>> List([FromQuery] PageRequest paging, CancellationToken cancellationToken, int? itemId = null, int? locationId = null) =>
        queries.ListAsync(itemId, locationId, paging, cancellationToken);

    /// <summary>One transfer. 404 transfer_not_found.</summary>
    [HttpGet("{id:int}")]
    public Task<TransferDetails> Get(int id, CancellationToken cancellationToken) => queries.GetAsync(id, cancellationToken);

    /// <summary>
    /// Moves stock from one location to another: a TRANSFER_OUT and a TRANSFER_IN movement. 409 insufficient_stock,
    /// 409 location_inactive, 400 transfer_same_location, 409 stock_negative_on_date (backdated), 400 posting_date_in_future,
    /// 400 fractional_quantity or quantity_too_precise (over 3 decimals).
    /// </summary>
    [HttpPost]
    [Authorize(Policy = ErpPolicies.WriteInventory)]
    [RequiresIdempotencyKey]
    public async Task<ActionResult<TransferDetails>> Create(TransferRequest body, CancellationToken cancellationToken)
    {
        var transfer = await commands.ExecuteAsync(
            new TransferStock(body.ItemId!.Value, body.FromLocationId!.Value, body.ToLocationId!.Value, body.Quantity!.Value, body.MovedOn, body.Note),
            cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = transfer.TransferId }, transfer);
    }

    /// <summary>
    /// Takes a whole transfer back, both movements, with reversals dated today. 409 movement_already_reversed,
    /// 409 insufficient_stock when the stock has already left the destination.
    /// </summary>
    [HttpPost("{id:int}/reverse")]
    [Authorize(Policy = ErpPolicies.WriteInventory)]
    [RequiresIdempotencyKey]
    public Task<TransferDetails> Reverse(int id, ReasonRequest body, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new ReverseTransfer(id, body.Reason!), cancellationToken);
}
