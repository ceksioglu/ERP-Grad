using Erp.Purchasing.Features.Returns;
using Erp.Shared.Commands;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Purchasing.Controllers;

/// <summary>Accepted goods sent back to suppliers. Anyone signed in reads them; Purchasing and Admin record them.</summary>
[ApiController]
[Route("api/purchase-returns")]
public sealed class PurchaseReturnsController(ICommandRunner commands, ReturnQueries queries) : ControllerBase
{
    /// <summary>Returns, newest first, optionally for one purchase order.</summary>
    [HttpGet]
    public Task<Paged<ReturnDetails>> List([FromQuery] PageRequest paging, CancellationToken cancellationToken, int? orderId = null) =>
        queries.ListAsync(orderId, paging, cancellationToken);

    /// <summary>One return. 404 purchase_return_not_found.</summary>
    [HttpGet("{id:int}")]
    public Task<ReturnDetails> Get(int id, CancellationToken cancellationToken) => queries.GetAsync(id, cancellationToken);

    /// <summary>
    /// Sends accepted goods of a receipt line back, with a PURCHASE_RETURN movement (PUR-18). With replacementExpected the
    /// order line can be received again. 409 return_exceeds_accepted, return_nothing_accepted, return_before_receipt,
    /// insufficient_stock, 400 posting_date_in_future.
    /// </summary>
    [HttpPost("~/api/goods-receipts/{receiptId:int}/lines/{lineId:int}/returns")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    [RequiresIdempotencyKey]
    public async Task<ActionResult<ReturnDetails>> Return(int receiptId, int lineId, ReturnRequest body, CancellationToken cancellationToken)
    {
        var purchaseReturn = await commands.ExecuteAsync(new ReturnGoods(receiptId, lineId, body), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = purchaseReturn.ReturnId }, purchaseReturn);
    }
}
