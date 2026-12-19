using Erp.Sales.Features.Adjustments;
using Erp.Shared.Commands;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Sales.Controllers;

[ApiController]
[Route("api/sales-orders/{orderId:int}/invoices/{invoiceId:int}")]
public sealed class SalesAdjustmentsController(ICommandRunner commands, AdjustmentQueries queries) : ControllerBase
{
    /// <summary>Receives customer goods into stock and issues their matching invoice credit in one transaction.</summary>
    [Authorize(Policy = ErpPolicies.WriteSales)]
    [HttpPost("returns")]
    [RequiresIdempotencyKey]
    public async Task<ActionResult<CreditPostingReceipt>> Return(int orderId, int invoiceId, CustomerReturnInput input, CancellationToken ct)
    {
        var receipt = await commands.ExecuteAsync(new RecordCustomerReturn(orderId, invoiceId, input), ct);
        return CreatedAtAction(nameof(GetCredit), new { orderId, invoiceId, creditNoteId = receipt.CreditNote.CreditNoteId }, receipt);
    }

    /// <summary>Issues a credit for the invoice without posting a stock movement.</summary>
    [Authorize(Policy = ErpPolicies.WriteSales)]
    [HttpPost("credit-notes")]
    [RequiresIdempotencyKey]
    public async Task<ActionResult<CreditPostingReceipt>> Credit(int orderId, int invoiceId, CreditNoteInput input, CancellationToken ct)
    {
        var receipt = await commands.ExecuteAsync(new IssueCreditNote(orderId, invoiceId, input), ct);
        return CreatedAtAction(nameof(GetCredit), new { orderId, invoiceId, creditNoteId = receipt.CreditNote.CreditNoteId }, receipt);
    }

    /// <summary>Reads a credit note and any stock return rows it covers.</summary>
    [HttpGet("credit-notes/{creditNoteId:int}")]
    public Task<CreditNoteView> GetCredit(int orderId, int invoiceId, int creditNoteId, CancellationToken ct)
        => queries.GetCreditAsync(orderId, invoiceId, creditNoteId, ct);

    /// <summary>Records money already returned to the customer; does not transfer money.</summary>
    [Authorize(Policy = ErpPolicies.WriteSales)]
    [HttpPost("refunds")]
    [RequiresIdempotencyKey]
    public async Task<ActionResult<RefundReceipt>> Refund(int orderId, int invoiceId, RefundInput input, CancellationToken ct)
    {
        var receipt = await commands.ExecuteAsync(new RecordRefund(orderId, invoiceId, input), ct);
        return CreatedAtAction(nameof(GetRefund), new { orderId, invoiceId, refundId = receipt.PaymentId }, receipt);
    }

    /// <summary>Reads a recorded refund with the invoice's current refund total and balance.</summary>
    [HttpGet("refunds/{refundId:int}")]
    public Task<RefundReceipt> GetRefund(int orderId, int invoiceId, int refundId, CancellationToken ct)
        => queries.GetRefundAsync(orderId, invoiceId, refundId, ct);

    /// <summary>Reverses the original stock movement for an entirely unbilled sales line.</summary>
    [Authorize(Policy = ErpPolicies.WriteSales)]
    [HttpPost("/api/sales-orders/{orderId:int}/shipments/{shipmentId:int}/reversal")]
    [RequiresIdempotencyKey]
    public async Task<ActionResult<ShipmentReversalView>> Reverse(int orderId, int shipmentId, ShipmentReversalInput input, CancellationToken ct)
        => Ok(await commands.ExecuteAsync(new ReverseUnbilledShipment(orderId, shipmentId, input), ct));
}
