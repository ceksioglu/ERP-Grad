using Erp.Purchasing.Features.Payments;
using Erp.Shared.Commands;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Purchasing.Controllers;

/// <summary>Payments to suppliers and refunds from them. Anyone signed in reads them; Purchasing and Admin record them.</summary>
[ApiController]
[Route("api/supplier-payments")]
public sealed class SupplierPaymentsController(ICommandRunner commands, PaymentQueries queries) : ControllerBase
{
    /// <summary>Payments, newest first, optionally for one supplier or one invoice.</summary>
    [HttpGet]
    public Task<Paged<PaymentSummary>> List([FromQuery] PageRequest paging, CancellationToken cancellationToken, int? supplierId = null, int? invoiceId = null) =>
        queries.ListAsync(supplierId, invoiceId, paging, cancellationToken);

    /// <summary>One payment with its allocations, and the payment that reversed it, if any. 404 supplier_payment_not_found.</summary>
    [HttpGet("{id:int}")]
    public Task<PaymentDetails> Get(int id, CancellationToken cancellationToken) => queries.GetAsync(id, cancellationToken);

    /// <summary>
    /// Records a payment (or a refund) and assigns it to invoices of the same supplier and currency.
    /// 409 invoice_not_approved, invoice_disputed (PUR-13), payment_supplier_mismatch, payment_before_invoice (PUR-14),
    /// payment_exceeds_balance, allocation_exceeds_payment, payment_not_allocated (PUR-15), refund_exceeds_overpaid (PUR-19), 400 posting_date_in_future.
    /// </summary>
    [HttpPost]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    [RequiresIdempotencyKey]
    public async Task<ActionResult<PaymentDetails>> Record(PaymentRequest body, CancellationToken cancellationToken)
    {
        var payment = await commands.ExecuteAsync(new RecordPayment(body), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = payment.PaymentId }, payment);
    }

    /// <summary>
    /// Reverses a payment with a new, opposite record dated today, and lowers its invoices' paid amounts (PUR-16).
    /// 409 supplier_payment_already_reversed, supplier_payment_reversal_final.
    /// </summary>
    [HttpPost("{id:int}/reverse")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    [RequiresIdempotencyKey]
    public async Task<ActionResult<PaymentDetails>> Reverse(int id, CancellationToken cancellationToken)
    {
        var reversal = await commands.ExecuteAsync(new ReversePayment(id), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = reversal.PaymentId }, reversal);
    }
}
