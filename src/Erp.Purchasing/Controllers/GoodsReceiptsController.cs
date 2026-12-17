using Erp.Purchasing.Features.Receipts;
using Erp.Shared.Commands;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;

namespace Erp.Purchasing.Controllers;

/// <summary>Goods received from suppliers. Anyone signed in reads them; Purchasing and Admin record them.</summary>
[ApiController]
[Route("api/goods-receipts")]
public sealed class GoodsReceiptsController(ICommandRunner commands, ReceiptQueries queries) : ControllerBase
{
    /// <summary>
    /// The goods receipt report: one row per receipt line, newest receipt first, at most 500. It runs
    /// database/reports/p2p/goods-receipts.sql, the same file you can run with psql. Filter by days received
    /// (from, to) or by one receipt (receiptId).
    /// </summary>
    [HttpGet("report")]
    public Task<IReadOnlyList<ReceiptReportRow>> Report(
        [FromServices] ReceiptReportQueries report, CancellationToken cancellationToken, DateOnly? from = null, DateOnly? to = null, int? receiptId = null) =>
        report.RunAsync(from, to, receiptId, cancellationToken);

    /// <summary>The goods receipt screen, in Development only. Its data comes from the endpoints above, signed in.</summary>
    [AllowAnonymous]
    [HttpGet("~/purchasing/goods-receipts")]
    [ApiExplorerSettings(IgnoreApi = true)]
    public IActionResult Screen([FromServices] IWebHostEnvironment environment) => DemoPage(environment, "Erp.Purchasing.Demo.GoodsReceipts.html");

    /// <summary>
    /// The goods receipt report screen, in Development only: the report above on a page of its own.
    /// /purchasing/goods-receipts/report?receiptId=6 opens one receipt.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("~/purchasing/goods-receipts/report")]
    [ApiExplorerSettings(IgnoreApi = true)]
    public IActionResult ReportScreen([FromServices] IWebHostEnvironment environment) =>
        DemoPage(environment, "Erp.Purchasing.Demo.GoodsReceiptReport.html");

    /// <summary>Receipts, newest first, optionally for one purchase order.</summary>
    [HttpGet]
    public Task<Paged<ReceiptSummary>> List([FromQuery] PageRequest paging, CancellationToken cancellationToken, int? orderId = null) =>
        queries.ListAsync(orderId, paging, cancellationToken);

    /// <summary>One receipt with its lines, stock movements, billed and returned quantities. 404 goods_receipt_not_found.</summary>
    [HttpGet("{id:int}")]
    public Task<ReceiptDetails> Get(int id, CancellationToken cancellationToken) => queries.GetAsync(id, cancellationToken);

    /// <summary>
    /// Records a delivery on an approved or sent order, after inspection. Accepted goods enter stock with a RECEIPT
    /// movement each (PUR-8); rejected goods don't. Send an Idempotency-Key: a retry with the same key returns the same
    /// receipt and posts nothing again.
    /// 409 purchase_order_not_open, 409 receipt_before_order_date (PUR-5), 409 receipt_exceeds_ordered (PUR-7),
    /// 400 rejection_reason_required, 400 receipt_line_empty (PUR-6), 409 purchasing_item_inactive or item_not_purchasable
    /// (PUR-1), 409 location_inactive, 400 posting_date_in_future, 400 fractional_quantity.
    /// </summary>
    [HttpPost("~/api/purchase-orders/{orderId:int}/receipts")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    [RequiresIdempotencyKey]
    public async Task<ActionResult<ReceiptDetails>> Post(int orderId, ReceiptRequest body, CancellationToken cancellationToken)
    {
        var receipt = await commands.ExecuteAsync(new PostGoodsReceipt(orderId, body), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = receipt.ReceiptId }, receipt);
    }

    private IActionResult DemoPage(IWebHostEnvironment environment, string resource)
    {
        if (!environment.IsDevelopment())
        {
            return NotFound();
        }
        var content = typeof(GoodsReceiptsController).Assembly.GetManifestResourceStream(resource);
        return content is null ? NotFound() : File(content, "text/html; charset=utf-8");
    }
}
