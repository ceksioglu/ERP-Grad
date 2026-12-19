using System.ComponentModel.DataAnnotations;
using Erp.Shared.Commands;

namespace Erp.Purchasing.Features.Returns;

/// <param name="Quantity">How much accepted stock goes back: no more than was accepted and not yet returned (PUR-18).</param>
/// <param name="Reason">Why it goes back.</param>
/// <param name="ReplacementExpected">True when the supplier will send replacements: the order line's received quantity goes down, so they can be received again (PUR-18).</param>
/// <param name="ReturnedOn">The day the goods left, today by default: not before the receipt, not in the future.</param>
public sealed record ReturnRequest(
    [Range(typeof(decimal), "0.001", "999999999.999")] decimal Quantity,
    [Required, StringLength(1000, MinimumLength = 1)] string? Reason,
    bool ReplacementExpected = false,
    DateOnly? ReturnedOn = null);

public sealed record ReturnDetails(
    int ReturnId, int OrderId, int ReceiptLineId, int ItemId, int LocationId, decimal Quantity, int MovementId, string Reason, int? CreditNoteId);

/// <summary>
/// Sends accepted goods back to the supplier, in one transaction: the return, its PURCHASE_RETURN movement and the
/// receipt line's returned quantity, and with a replacement coming, the order line's received quantity.
/// </summary>
public sealed record ReturnGoods(int ReceiptId, int ReceiptLineId, ReturnRequest Request) : ICreateCommand<ReturnDetails>;
