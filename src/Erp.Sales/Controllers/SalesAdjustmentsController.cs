using Erp.Sales.Features.Adjustments;
using Erp.Shared.Commands;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Sales.Controllers;

[ApiController]
[Route("api/sales-orders/{orderId:int}/invoices/{invoiceId:int}")]
public sealed class SalesAdjustmentsController(ICommandRunner commands, AdjustmentQueries queries) : ControllerBase
{
    /// <summary>
    /// Receives customer goods into stock and issues their matching invoice credit in one transaction. A serial-numbered
    /// item needs one serial number for each unit, all shipped on that order line and still with the customer;
    /// GET /api/item-units?orderLineId=… lists them. 400 serial_numbers_mismatch, 409 item_unit_not_with_customer.
    /// </summary>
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

    /// <summary>Lists the invoice's credit notes with the returns each covers, newest first.</summary>
    [HttpGet("credit-notes")]
    public Task<Paged<CreditNoteView>> ListCredits(int orderId, int invoiceId, [FromQuery] PageRequest paging, CancellationToken ct)
        => queries.ListCreditsAsync(orderId, invoiceId, paging, ct);

    /// <summary>Reads a credit note and any stock return rows it covers.</summary>
    [HttpGet("credit-notes/{creditNoteId:int}")]
    public Task<CreditNoteView> GetCredit(int orderId, int invoiceId, int creditNoteId, CancellationToken ct)
        => queries.GetCreditAsync(orderId, invoiceId, creditNoteId, ct);

    /// <summary>Cancels a fully credited invoice eligible for replacement, without moving money or stock.</summary>
    [Authorize(Policy = ErpPolicies.WriteSales)]
    [HttpPost("cancel")]
    [RequiresIdempotencyKey]
    public Task<Erp.Sales.Features.Invoices.InvoiceView> Cancel(int orderId, int invoiceId, CancellationToken ct)
        => commands.ExecuteAsync(new CancelCustomerInvoice(orderId, invoiceId), ct);

    /// <summary>Reverses an eligible financial credit with an immutable compensating record.</summary>
    [Authorize(Policy = ErpPolicies.WriteSales)]
    [HttpPost("credit-notes/{creditNoteId:int}/reversal")]
    [RequiresIdempotencyKey]
    public async Task<ActionResult<CreditPostingReceipt>> ReverseCredit(int orderId, int invoiceId, int creditNoteId,
        ReverseCreditNoteInput input, CancellationToken ct)
    {
        var receipt = await commands.ExecuteAsync(new ReverseCustomerCreditNote(orderId, invoiceId, creditNoteId, input), ct);
        return CreatedAtAction(nameof(GetCredit), new { orderId, invoiceId, creditNoteId = receipt.CreditNote.CreditNoteId }, receipt);
    }

    /// <summary>Records money already returned to the customer; does not transfer money.</summary>
    [Authorize(Policy = ErpPolicies.WriteSales)]
    [HttpPost("refunds")]
    [RequiresIdempotencyKey]
    public async Task<ActionResult<RefundReceipt>> Refund(int orderId, int invoiceId, RefundInput input, CancellationToken ct)
    {
        var receipt = await commands.ExecuteAsync(new RecordRefund(orderId, invoiceId, input), ct);
        return CreatedAtAction(nameof(GetRefund), new { orderId, invoiceId, refundId = receipt.PaymentId }, receipt);
    }

    /// <summary>Corrects a refund entry with a same-value ledger reversal; no money is transferred.</summary>
    [Authorize(Policy = ErpPolicies.WriteSales)]
    [HttpPost("refunds/{refundId:int}/reverse")]
    [RequiresIdempotencyKey]
    public async Task<ActionResult<RefundReceipt>> ReverseRefund(int orderId, int invoiceId, int refundId,
        RefundReversalInput input, CancellationToken ct)
    {
        var receipt = await commands.ExecuteAsync(new ReverseCustomerRefund(orderId, invoiceId, refundId, input), ct);
        return CreatedAtAction(nameof(GetRefund), new { orderId, invoiceId, refundId = receipt.PaymentId }, receipt);
    }

    /// <summary>Reads a recorded refund or refund reversal with the invoice's current refund total and balance.</summary>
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
