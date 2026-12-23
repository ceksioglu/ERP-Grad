using System.ComponentModel.DataAnnotations;
using Erp.Shared.Commands;

namespace Erp.Purchasing.Features.Invoices;

/// <param name="CreditNoteNo">The supplier's credit note number, unique per supplier (PUR-9).</param>
/// <param name="IssuedOn">The credit note's date: not in the future, and not before the invoice's (PUR-19).</param>
/// <param name="Reason">Why the supplier credits us, such as returned goods or a price correction.</param>
/// <param name="SubtotalAmount">The credited amount before tax.</param>
/// <param name="TaxAmount">The credited tax. Send 0 when there is none.</param>
/// <param name="ReturnIds">Purchase returns of the invoice's order that this note settles, if any.</param>
public sealed record CreditNoteRequest(
    [Required, StringLength(48, MinimumLength = 1)] string? CreditNoteNo,
    [Required] DateOnly? IssuedOn,
    [Required, StringLength(1000, MinimumLength = 1)] string? Reason,
    [Required, Range(typeof(decimal), "0", "99999999999999999999.99")] decimal? SubtotalAmount,
    [Required, Range(typeof(decimal), "0", "99999999999999999999.99")] decimal? TaxAmount,
    IReadOnlyList<int>? ReturnIds = null);

public sealed record CreditNoteDetails(
    int CreditNoteId, string CreditNoteNo, int InvoiceId, DateOnly IssuedOn, string Reason, decimal SubtotalAmount, decimal TaxAmount,
    decimal TotalAmount, int RecordedBy, int? ReversesCreditNoteId, int? ReversedByCreditNoteId, IReadOnlyList<int> ReturnIds);

/// <summary>Records a supplier credit note: it lowers what we owe on the invoice (PUR-19).</summary>
public sealed record IssueCreditNote(int InvoiceId, CreditNoteRequest Request) : ICreateCommand<CreditNoteDetails>;

/// <summary>Cancels a credit note with a reversing one dated today.</summary>
public sealed record ReverseCreditNote(int InvoiceId, int CreditNoteId) : ICreateCommand<CreditNoteDetails>;
