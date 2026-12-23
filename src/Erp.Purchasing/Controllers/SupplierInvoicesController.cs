using Erp.Purchasing.Features.Invoices;
using Erp.Shared.Commands;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Purchasing.Controllers;

/// <summary>Supplier invoices, their three-way match and approval. Anyone signed in reads them; Purchasing and Admin write.</summary>
[ApiController]
[Route("api/supplier-invoices")]
public sealed class SupplierInvoicesController(ICommandRunner commands, InvoiceQueries queries) : ControllerBase
{
    /// <summary>Invoices, newest first, optionally by status (RECEIVED, APPROVED, DISPUTED, CANCELLED), supplier or order.</summary>
    [HttpGet]
    public Task<Paged<InvoiceSummary>> List(
        [FromQuery] PageRequest paging, CancellationToken cancellationToken, string? status = null, int? supplierId = null, int? orderId = null) =>
        queries.ListAsync(status, supplierId, orderId, paging, cancellationToken);

    /// <summary>One invoice with its lines, totals and balance due. 404 supplier_invoice_not_found.</summary>
    [HttpGet("{id:int}")]
    public Task<InvoiceDetails> Get(int id, CancellationToken cancellationToken) => queries.GetAsync(id, cancellationToken);

    /// <summary>
    /// The three-way match (PUR-12): each line against its stored order line and receipt line, with quantity, price
    /// and amount variances. Credit notes on the invoice can cover lines billed above the order price (P-10). 404
    /// supplier_invoice_not_found.
    /// </summary>
    [HttpGet("{id:int}/three-way-match")]
    public Task<ThreeWayMatch> Match(int id, CancellationToken cancellationToken) => queries.MatchAsync(id, cancellationToken);

    /// <summary>
    /// Records a supplier invoice for an order, with the order's supplier and currency (PUR-9). Its totals are the sum of
    /// its lines plus tax (PUR-10). 409 supplier_invoice_number_taken, supplier_invoice_before_order (PUR-9),
    /// 400 invoice_line_not_on_order, 409 invoice_exceeds_accepted (PUR-11), 400 supplier_invoice_due_before_issue,
    /// 400 posting_date_in_future.
    /// </summary>
    [HttpPost]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    [RequiresIdempotencyKey]
    public async Task<ActionResult<InvoiceDetails>> Record(InvoiceRequest body, CancellationToken cancellationToken)
    {
        var invoice = await commands.ExecuteAsync(new RecordInvoice(body), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = invoice.InvoiceId }, invoice);
    }

    /// <summary>
    /// Adds lines to an invoice that hasn't been approved, for example once the goods arrive (PUR-11). Lines can't be
    /// changed or deleted afterwards (PUR-17). 409 supplier_invoice_not_open, posting_period_closed when its date is in a
    /// closed period (CORE-7), and the line checks of Record.
    /// </summary>
    [HttpPost("{id:int}/lines")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    [RequiresIdempotencyKey]
    public async Task<ActionResult<InvoiceDetails>> AddLines(int id, InvoiceLinesRequest body, CancellationToken cancellationToken)
    {
        var invoice = await commands.ExecuteAsync(new AddInvoiceLines(id, body.Lines!), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id }, invoice);
    }

    /// <summary>Approves a received invoice whose three-way match passes, with the caller as approver. 409 three_way_match_failed, supplier_invoice_empty.</summary>
    [HttpPost("{id:int}/approve")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    [RequiresIdempotencyKey]
    public Task<InvoiceDetails> Approve(int id, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new ChangeInvoiceStatus(id, InvoiceAction.Approve), cancellationToken);

    /// <summary>Disputes an invoice: it can't be paid until resolved (PUR-13). 409 supplier_invoice_status_invalid.</summary>
    [HttpPost("{id:int}/dispute")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    [RequiresIdempotencyKey]
    public Task<InvoiceDetails> Dispute(int id, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new ChangeInvoiceStatus(id, InvoiceAction.Dispute), cancellationToken);

    /// <summary>Ends a dispute: back to APPROVED if it was approved before, else RECEIVED. 409 supplier_invoice_status_invalid.</summary>
    [HttpPost("{id:int}/resolve")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    [RequiresIdempotencyKey]
    public Task<InvoiceDetails> Resolve(int id, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new ChangeInvoiceStatus(id, InvoiceAction.Resolve), cancellationToken);

    /// <summary>
    /// Cancels an invoice nothing was paid or credited on; invoices are never deleted (PUR-17). Its receipt lines can be
    /// billed again, and its number can be used again (PUR-9). 409 supplier_invoice_has_settlements,
    /// supplier_invoice_status_invalid, posting_period_closed when it has lines and is dated in a closed period (CORE-7).
    /// </summary>
    [HttpPost("{id:int}/cancel")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    [RequiresIdempotencyKey]
    public Task<InvoiceDetails> Cancel(int id, CancellationToken cancellationToken) =>
        commands.ExecuteAsync(new ChangeInvoiceStatus(id, InvoiceAction.Cancel), cancellationToken);

    /// <summary>The invoice's credit notes and their reversals. 404 supplier_invoice_not_found.</summary>
    [HttpGet("{id:int}/credit-notes")]
    public Task<IReadOnlyList<CreditNoteDetails>> CreditNotes(int id, CancellationToken cancellationToken) =>
        queries.ListCreditNotesAsync(id, cancellationToken);

    /// <summary>
    /// Records the supplier's credit note: it lowers the balance due. Credit notes can't exceed the invoice total or be
    /// dated before it (PUR-19), and each supplier's credit note numbers are unique (PUR-9). 409 credit_note_exceeds_total,
    /// credit_note_before_invoice, credit_note_number_taken, credit_note_return_invalid.
    /// </summary>
    [HttpPost("{id:int}/credit-notes")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    [RequiresIdempotencyKey]
    public async Task<ActionResult<CreditNoteDetails>> IssueCreditNote(int id, CreditNoteRequest body, CancellationToken cancellationToken)
    {
        var note = await commands.ExecuteAsync(new IssueCreditNote(id, body), cancellationToken);
        return CreatedAtAction(nameof(CreditNotes), new { id }, note);
    }

    /// <summary>Cancels a credit note with a reversing one dated today. 409 credit_note_already_reversed, credit_note_reversal_final.</summary>
    [HttpPost("{id:int}/credit-notes/{creditNoteId:int}/reverse")]
    [Authorize(Policy = ErpPolicies.WritePurchasing)]
    [RequiresIdempotencyKey]
    public async Task<ActionResult<CreditNoteDetails>> ReverseCreditNote(int id, int creditNoteId, CancellationToken cancellationToken)
    {
        var note = await commands.ExecuteAsync(new ReverseCreditNote(id, creditNoteId), cancellationToken);
        return CreatedAtAction(nameof(CreditNotes), new { id }, note);
    }
}
