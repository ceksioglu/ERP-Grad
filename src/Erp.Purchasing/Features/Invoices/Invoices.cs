using System.ComponentModel.DataAnnotations;
using Erp.Shared.Commands;
using Erp.Shared.Resources;

namespace Erp.Purchasing.Features.Invoices;

/// <param name="ReceiptLineId">The receipt line billed: received on the invoice's order (PUR-11).</param>
/// <param name="Quantity">How much is billed: together with earlier invoices, no more than was accepted (PUR-11).</param>
/// <param name="UnitPrice">The supplier's price per unit before tax; the order price by default.</param>
/// <param name="TaxRate">VAT in percent; 20 by default.</param>
public sealed record InvoiceLineRequest(
    [Required] int? ReceiptLineId,
    [Range(typeof(decimal), "0.001", "999999999.999")] decimal Quantity,
    [Range(typeof(decimal), "0", "9999999999.99")] decimal? UnitPrice = null,
    [Range(typeof(decimal), "0", "100")] decimal? TaxRate = null);

/// <param name="OrderId">The purchase order billed. The invoice takes its supplier and currency (PUR-9).</param>
/// <param name="InvoiceNo">The supplier's invoice number, unique per supplier among invoices that aren't cancelled (PUR-9).</param>
/// <param name="IssuedOn">The invoice date: not in the future, and not before the order's (PUR-9).</param>
/// <param name="DueOn">The due date; the invoice date plus the order's payment terms by default.</param>
/// <param name="Lines">The lines. Leave them out when the invoice arrives before the goods, and add them later (PUR-11).</param>
public sealed record InvoiceRequest(
    [Required] int? OrderId,
    [Required, StringLength(50, MinimumLength = 1)] string? InvoiceNo,
    [Required] DateOnly? IssuedOn,
    DateOnly? DueOn = null,
    IReadOnlyList<InvoiceLineRequest>? Lines = null);

/// <param name="Lines">The lines to add.</param>
public sealed record InvoiceLinesRequest([Required, MinLength(1)] IReadOnlyList<InvoiceLineRequest>? Lines);

public sealed record InvoiceLineDetails(
    int InvoiceLineId, int LineNo, int ReceiptLineId, int ItemId, string ItemCode, decimal Quantity, decimal UnitPrice, decimal TaxRate,
    decimal NetAmount, decimal TaxAmount);

public sealed record InvoiceDetails(
    int InvoiceId, string InvoiceNo, int OrderId, string OrderNo, int SupplierId, string CurrencyCode, DateOnly IssuedOn, DateOnly DueOn,
    decimal SubtotalAmount, decimal TaxAmount, decimal TotalAmount, decimal PaidAmount, decimal CreditedAmount, decimal RefundedAmount,
    decimal BalanceDue, string Status, int RecordedBy, int? ApprovedBy, IReadOnlyList<InvoiceLineDetails> Lines)
{
    /// <summary>Status in the caller's language.</summary>
    public string StatusLabel => Labels.Get("supplier_invoice_status", Status);
}

public sealed record InvoiceSummary(
    int InvoiceId, string InvoiceNo, int OrderId, int SupplierId, string CurrencyCode, DateOnly IssuedOn, DateOnly DueOn, decimal TotalAmount,
    decimal BalanceDue, string Status)
{
    /// <summary>Status in the caller's language.</summary>
    public string StatusLabel => Labels.Get("supplier_invoice_status", Status);
}

/// <summary>
/// One invoice line compared with the stored order and receipt (PUR-12). Nobody types these figures in.
/// BilledQuantity is everything billed on the receipt line by invoices that aren't cancelled, less its returns settled by
/// a credit note; QuantityVariance is that minus what was kept (accepted minus returned);
/// PriceVariance is the invoice price minus the order price; AmountVariance is this line's value at the invoice price
/// minus its value at the order price; PriceMatched says it's no more than the lower of 1.00 TRY and 0.5% of the value at
/// the order price, or that credit notes take off what was billed above that. OrderLineBilledQuantity is everything billed on the order line by invoices that
/// aren't cancelled, less returns settled by a credit note; OrderLineKeptQuantity is what all the order line's receipts
/// accepted minus what was returned. Billed can't exceed kept, so replacement goods are billed only once their return
/// is credited, whether or not the line is fully delivered.
/// </summary>
public sealed record MatchLine(
    int InvoiceLineId, int LineNo, int ReceiptLineId, string ItemCode, decimal OrderedQuantity, decimal OrderPrice, decimal AcceptedQuantity,
    decimal ReturnedQuantity, decimal BilledQuantity, decimal InvoiceQuantity, decimal InvoicePrice, decimal QuantityVariance,
    decimal PriceVariance, decimal AmountVariance, decimal OrderLineBilledQuantity, decimal OrderLineKeptQuantity, bool PriceMatched, bool Matched);

/// <summary>
/// The three-way match of a supplier invoice: matched when every line is. PriceCreditedAmount is what the invoice's credit
/// notes take off its prices before VAT, and PriceCreditedTax the VAT: what they credit beyond the returned goods they settle.
/// </summary>
public sealed record ThreeWayMatch(
    int InvoiceId, string InvoiceNo, string OrderNo, bool Matched, IReadOnlyList<MatchLine> Lines, decimal PriceCreditedAmount,
    decimal PriceCreditedTax);

/// <summary>Records a supplier invoice in RECEIVED status, recorded by the caller.</summary>
public sealed record RecordInvoice(InvoiceRequest Request) : ICreateCommand<InvoiceDetails>;

/// <summary>Adds lines to an invoice that hasn't been approved.</summary>
public sealed record AddInvoiceLines(int InvoiceId, IReadOnlyList<InvoiceLineRequest> Lines) : ICreateCommand<InvoiceDetails>;

/// <summary>What a status change does to a supplier invoice.</summary>
public enum InvoiceAction
{
    /// <summary>RECEIVED to APPROVED, with the caller as approver, when the three-way match passes (PUR-12).</summary>
    Approve,

    /// <summary>RECEIVED or APPROVED to DISPUTED: it can't be paid until the dispute is resolved (PUR-13).</summary>
    Dispute,

    /// <summary>DISPUTED back to APPROVED if it was approved before, else RECEIVED.</summary>
    Resolve,

    /// <summary>To CANCELLED while nothing was paid or credited; its lines no longer count as billed.</summary>
    Cancel,
}

/// <summary>Moves a supplier invoice through approval.</summary>
public sealed record ChangeInvoiceStatus(int InvoiceId, InvoiceAction Action) : ICommand<InvoiceDetails>;
