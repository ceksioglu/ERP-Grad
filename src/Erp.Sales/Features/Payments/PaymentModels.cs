using System.ComponentModel.DataAnnotations;
using Erp.Shared.Commands;

namespace Erp.Sales.Features.Payments;

public sealed record PaymentInput(
    [Required, StringLength(32)] string PaymentNo,
    DateOnly PaidOn,
    [Range(typeof(decimal), "0.01", "99999999999999999999.99")] decimal Amount);

public sealed record PaymentView(
    int PaymentId, string PaymentNo, int InvoiceId, DateOnly PaidOn, decimal Amount, string CurrencyCode, int? ReversesPaymentId);

public sealed record PaymentReceipt(
    PaymentView Payment, decimal InvoiceTotal, decimal PaidAmount, decimal BalanceDue);

public sealed record PaymentHistoryItem(int PaymentId, string PaymentNo, int InvoiceId, DateOnly PaidOn, decimal Amount,
    string CurrencyCode, string PaymentType, int? ReversesPaymentId, string PaymentTypeLabel);


public sealed record RecordPayment(int OrderId, int InvoiceId, PaymentInput Input) : ICreateCommand<PaymentReceipt>;

public sealed record PaymentReversalInput([Required, StringLength(32)] string PaymentNo, DateOnly PaidOn);
public sealed record ReversePayment(int OrderId, int InvoiceId, int PaymentId, PaymentReversalInput Input)
    : ICreateCommand<PaymentReceipt>;
