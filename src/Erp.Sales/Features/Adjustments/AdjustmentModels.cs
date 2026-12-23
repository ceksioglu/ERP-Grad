using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Erp.Shared.Commands;

namespace Erp.Sales.Features.Adjustments;

public sealed record ReturnLineInput(int OrderLineId, int LocationId, decimal Quantity,
    // SAL-16: one for each unit of a serial-numbered item; none for others. Left out of the JSON when it's missing, so a
    // return sent before this field existed can still be retried: its request keeps the same hash.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? SerialNumbers = null);
public sealed record CustomerReturnInput(
    [Required, StringLength(24)] string CreditNoteNo, [Required] DateOnly? ReturnedOn,
    [Required, StringLength(500)] string Reason, [Required] ReturnLineInput[] Lines);
public sealed record CreditNoteInput(
    [Required, StringLength(24)] string CreditNoteNo, [Required] DateOnly? IssuedOn,
    [Required, StringLength(500)] string Reason, [Required] decimal? SubtotalAmount, [Required] decimal? TaxAmount);
public sealed record RefundInput(
    [Required, StringLength(32)] string PaymentNo, [Required] DateOnly? PaidOn, [Required] decimal? Amount);
public sealed record RefundReversalInput([Required, StringLength(32)] string PaymentNo, [Required] DateOnly? PaidOn);
public sealed record ShipmentReversalInput([Required, StringLength(500)] string Reason);
public sealed record ReturnLineView(int ReturnId, int OrderLineId, int LocationId, decimal Quantity, int MovementId);
public sealed record CreditNoteView(int CreditNoteId, string CreditNoteNo, int InvoiceId, DateOnly IssuedOn,
    string Reason, decimal SubtotalAmount, decimal TaxAmount, string CurrencyCode, ReturnLineView[] Returns, int? ReversesCreditNoteId = null);
public sealed record CreditPostingReceipt(CreditNoteView CreditNote, decimal CreditedAmount, decimal BalanceDue);
public sealed record RefundReceipt(int PaymentId, string PaymentNo, int InvoiceId, DateOnly PaidOn,
    decimal Amount, string CurrencyCode, decimal RefundedAmount, decimal BalanceDue, int? ReversesPaymentId = null);
public sealed record ShipmentReversalView(int ShipmentId, int ReversalMovementId, int OrderLineId, decimal Quantity);

public sealed record RecordCustomerReturn(int OrderId, int InvoiceId, CustomerReturnInput Input)
    : ICreateCommand<CreditPostingReceipt>;
public sealed record IssueCreditNote(int OrderId, int InvoiceId, CreditNoteInput Input)
    : ICreateCommand<CreditPostingReceipt>;
public sealed record RecordRefund(int OrderId, int InvoiceId, RefundInput Input)
    : ICreateCommand<RefundReceipt>;
public sealed record ReverseCustomerRefund(int OrderId, int InvoiceId, int RefundId, RefundReversalInput Input)
    : ICreateCommand<RefundReceipt>;
public sealed record ReverseUnbilledShipment(int OrderId, int ShipmentId, ShipmentReversalInput Input)
    : ICommand<ShipmentReversalView>;

public sealed record ReverseCreditNoteInput(
    [Required, StringLength(24)] string CreditNoteNo, [Required, StringLength(500)] string Reason);
public sealed record CancelCustomerInvoice(int OrderId, int InvoiceId)
    : ICommand<Erp.Sales.Features.Invoices.InvoiceView>;
public sealed record ReverseCustomerCreditNote(int OrderId, int InvoiceId, int CreditNoteId, ReverseCreditNoteInput Input)
    : ICreateCommand<CreditPostingReceipt>;
