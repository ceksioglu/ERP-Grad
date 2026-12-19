using System.ComponentModel.DataAnnotations;
using Erp.Shared.Commands;

namespace Erp.Sales.Features.Adjustments;

public sealed record ReturnLineInput(int OrderLineId, int LocationId, decimal Quantity);
public sealed record CustomerReturnInput(
    [Required, StringLength(24)] string CreditNoteNo, [Required] DateOnly? ReturnedOn,
    [Required, StringLength(500)] string Reason, [Required] ReturnLineInput[] Lines);
public sealed record CreditNoteInput(
    [Required, StringLength(24)] string CreditNoteNo, [Required] DateOnly? IssuedOn,
    [Required, StringLength(500)] string Reason, [Required] decimal? SubtotalAmount, [Required] decimal? TaxAmount);
public sealed record RefundInput(
    [Required, StringLength(32)] string PaymentNo, [Required] DateOnly? PaidOn, [Required] decimal? Amount);
public sealed record ShipmentReversalInput([Required, StringLength(500)] string Reason);
public sealed record ReturnLineView(int ReturnId, int OrderLineId, int LocationId, decimal Quantity, int MovementId);
public sealed record CreditNoteView(int CreditNoteId, string CreditNoteNo, int InvoiceId, DateOnly IssuedOn,
    string Reason, decimal SubtotalAmount, decimal TaxAmount, string CurrencyCode, ReturnLineView[] Returns);
public sealed record CreditPostingReceipt(CreditNoteView CreditNote, decimal CreditedAmount, decimal BalanceDue);
public sealed record RefundReceipt(int PaymentId, string PaymentNo, int InvoiceId, DateOnly PaidOn,
    decimal Amount, string CurrencyCode, decimal RefundedAmount, decimal BalanceDue);
public sealed record ShipmentReversalView(int ShipmentId, int ReversalMovementId, int OrderLineId, decimal Quantity);

public sealed record RecordCustomerReturn(int OrderId, int InvoiceId, CustomerReturnInput Input)
    : ICreateCommand<CreditPostingReceipt>;
public sealed record IssueCreditNote(int OrderId, int InvoiceId, CreditNoteInput Input)
    : ICreateCommand<CreditPostingReceipt>;
public sealed record RecordRefund(int OrderId, int InvoiceId, RefundInput Input)
    : ICreateCommand<RefundReceipt>;
public sealed record ReverseUnbilledShipment(int OrderId, int ShipmentId, ShipmentReversalInput Input)
    : ICommand<ShipmentReversalView>;
