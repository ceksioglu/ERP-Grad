using Erp.Sales.Features.Payments;
using Erp.Shared.Commands;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Sales.Controllers;

[ApiController]
[Route("api/sales-orders/{orderId:int}/invoices/{invoiceId:int}/payments")]
public sealed class SalesPaymentsController(ICommandRunner commands, PaymentQueries queries) : ControllerBase
{
    /// <summary>Lists recorded payments in descending ID order.</summary>
    [HttpGet]
    public Task<Paged<PaymentHistoryItem>> List(int orderId, int invoiceId, [FromQuery] PageRequest paging, CancellationToken ct) =>
        queries.ListAsync(orderId, invoiceId, paging, ct);

    /// <summary>Reads one customer receipt within an invoice.</summary>
    [HttpGet("{paymentId:int}")]
    public Task<PaymentView> Get(int orderId, int invoiceId, int paymentId, CancellationToken ct) =>
        queries.GetAsync(orderId, invoiceId, paymentId, ct);

    /// <summary>Records an amount already received, without transferring funds.</summary>
    [Authorize(Policy = ErpPolicies.WriteSales)]
    [HttpPost]
    [RequiresIdempotencyKey]
    public async Task<ActionResult<PaymentReceipt>> Record(int orderId, int invoiceId, PaymentInput input, CancellationToken ct)
    {
        var receipt = await commands.ExecuteAsync(new RecordPayment(orderId, invoiceId, input), ct);
        return CreatedAtAction(nameof(Get), new { orderId, invoiceId, paymentId = receipt.Payment.PaymentId }, receipt);
    }

    /// <summary>Corrects a recorded receipt without transferring funds.</summary>
    [Authorize(Policy = ErpPolicies.WriteSales)]
    [HttpPost("{paymentId:int}/reverse")]
    [RequiresIdempotencyKey]
    public async Task<ActionResult<PaymentReceipt>> Reverse(int orderId, int invoiceId, int paymentId,
        PaymentReversalInput input, CancellationToken ct)
    {
        var receipt = await commands.ExecuteAsync(new ReversePayment(orderId, invoiceId, paymentId, input), ct);
        return CreatedAtAction(nameof(Get), new { orderId, invoiceId, paymentId = receipt.Payment.PaymentId }, receipt);
    }
}
