using System.ComponentModel.DataAnnotations;
using Erp.Shared.Commands;

namespace Erp.Sales.Features.Invoices;

public sealed record InvoiceLineInput(
    [Range(1, int.MaxValue)] int OrderLineId,
    [Range(typeof(decimal), "0.001", "999999999.999")] decimal Quantity);

public sealed record InvoiceInput(
    [Required, StringLength(24)] string InvoiceNo,
    DateOnly IssuedOn,
    DateOnly DueOn,
    [Required, MinLength(1), MaxLength(100)] InvoiceLineInput[] Lines);

public sealed record InvoiceLineView(int LineNo, int OrderLineId, int ItemId, decimal Quantity, decimal UnitPrice,
    decimal TaxRate, decimal SubtotalAmount, decimal TaxAmount, decimal ReturnedQuantity);

public sealed record InvoiceView(int InvoiceId, string InvoiceNo, int OrderId, DateOnly IssuedOn, DateOnly DueOn,
    string CurrencyCode, decimal SubtotalAmount, decimal TaxAmount, decimal TotalAmount, string Status, string StatusLabel, InvoiceLineView[] Lines, decimal PaidAmount, decimal BalanceDue,
    decimal CreditedAmount, decimal RefundedAmount);

public sealed record InvoiceHistoryItem(int InvoiceId, string InvoiceNo, int OrderId, DateOnly IssuedOn, DateOnly DueOn,
    string CurrencyCode, decimal TotalAmount, decimal PaidAmount, decimal BalanceDue, string Status, string StatusLabel);

public sealed record IssueInvoice(int OrderId, InvoiceInput Input) : ICreateCommand<InvoiceView>;
