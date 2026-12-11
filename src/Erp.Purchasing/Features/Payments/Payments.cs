using System.ComponentModel.DataAnnotations;
using Erp.Shared.Commands;
using Erp.Shared.Resources;

namespace Erp.Purchasing.Features.Payments;

/// <param name="InvoiceId">An invoice of the payment's supplier and currency (PUR-14).</param>
/// <param name="Amount">How much of the payment goes to it: no more than its balance due (PUR-15, PUR-19), or for a refund, no more than was overpaid.</param>
public sealed record AllocationRequest(
    [Required] int? InvoiceId,
    [Range(typeof(decimal), "0.01", "99999999999999999999.99")] decimal Amount);

/// <param name="SupplierId">Who is paid, or who pays back.</param>
/// <param name="PaidOn">The day the money moved: not in the future (CORE-7), not before the invoices (PUR-14).</param>
/// <param name="PaymentMethod">BANK_TRANSFER, EFT, CHECK, CREDIT_CARD or CASH.</param>
/// <param name="CurrencyCode">The invoices' currency.</param>
/// <param name="Amount">The whole amount; the allocations can't add up to more (PUR-15).</param>
/// <param name="Allocations">Which invoices it pays, and how much of each.</param>
/// <param name="PaymentType">PAYMENT (the default) for money we pay, REFUND for money the supplier pays back after an overpayment (PUR-19).</param>
/// <param name="BankReference">The bank's reference.</param>
public sealed record PaymentRequest(
    [Required] int? SupplierId,
    [Required] DateOnly? PaidOn,
    [Required, RegularExpression("^(BANK_TRANSFER|EFT|CHECK|CREDIT_CARD|CASH)$")] string? PaymentMethod,
    [Required, RegularExpression("^[A-Z]{3}$")] string? CurrencyCode,
    [Range(typeof(decimal), "0.01", "99999999999999999999.99")] decimal Amount,
    [Required, MinLength(1)] IReadOnlyList<AllocationRequest>? Allocations,
    [RegularExpression("^(PAYMENT|REFUND)$")] string? PaymentType = null,
    [StringLength(64)] string? BankReference = null);

public sealed record AllocationDetails(int AllocationId, int InvoiceId, string InvoiceNo, decimal Amount);

public sealed record PaymentDetails(
    int PaymentId, string PaymentNo, int SupplierId, string PaymentType, DateOnly PaidOn, string PaymentMethod, string? BankReference,
    string CurrencyCode, decimal Amount, decimal AllocatedAmount, int RecordedBy, int? ReversesPaymentId, int? ReversedByPaymentId,
    IReadOnlyList<AllocationDetails> Allocations)
{
    /// <summary>PaymentType in the caller's language.</summary>
    public string PaymentTypeLabel => Labels.Get("supplier_payment_type", PaymentType);

    /// <summary>PaymentMethod in the caller's language.</summary>
    public string PaymentMethodLabel => Labels.Get("payment_method", PaymentMethod);
}

public sealed record PaymentSummary(
    int PaymentId, string PaymentNo, int SupplierId, string PaymentType, DateOnly PaidOn, string CurrencyCode, decimal Amount, int? ReversesPaymentId)
{
    /// <summary>PaymentType in the caller's language.</summary>
    public string PaymentTypeLabel => Labels.Get("supplier_payment_type", PaymentType);
}

/// <summary>Records a payment to a supplier, or a refund from one, and assigns it to invoices.</summary>
public sealed record RecordPayment(PaymentRequest Request) : ICreateCommand<PaymentDetails>;

/// <summary>
/// Takes a payment back with a reversing payment dated today, and lowers its invoices' paid (or refunded) amounts
/// (PUR-16). Payments themselves are never changed or deleted.
/// </summary>
public sealed record ReversePayment(int PaymentId) : ICreateCommand<PaymentDetails>;
