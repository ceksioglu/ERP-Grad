using System.ComponentModel.DataAnnotations;
using Erp.Shared.Commands;
using Erp.Shared.Resources;

namespace Erp.Purchasing.Features.Receipts;

/// <param name="OrderLineId">The order line the goods are for.</param>
/// <param name="AcceptedQuantity">What passed inspection. Only this enters stock (PUR-8), up to what's still open on the line (PUR-7).</param>
/// <param name="RejectedQuantity">What failed inspection and goes back. It never enters stock.</param>
/// <param name="RejectionReason">Why goods were rejected: required when any were (PUR-6).</param>
public sealed record GoodsReceiptLineRequest(
    [Required] int? OrderLineId,
    [Range(typeof(decimal), "0", "999999999.999")] decimal AcceptedQuantity,
    [Range(typeof(decimal), "0", "999999999.999")] decimal RejectedQuantity = 0,
    [StringLength(1000)] string? RejectionReason = null);

/// <param name="LocationId">The stock location the accepted goods go to. It must be active.</param>
/// <param name="DeliveryNoteNo">The supplier's delivery note (irsaliye) number.</param>
/// <param name="Lines">One line per order line delivered.</param>
/// <param name="ReceivedOn">The day the goods arrived, today by default: not before the order date (PUR-5) and not in the future (CORE-7).</param>
/// <param name="InspectedBy">The employee who inspected the goods; the caller by default.</param>
/// <param name="Notes">Free text.</param>
public sealed record GoodsReceiptRequest(
    [Required] int? LocationId,
    [Required, StringLength(50, MinimumLength = 1)] string? DeliveryNoteNo,
    [Required, MinLength(1)] IReadOnlyList<GoodsReceiptLineRequest>? Lines,
    DateOnly? ReceivedOn = null,
    int? InspectedBy = null,
    [StringLength(2000)] string? Notes = null);

public sealed record ReceiptLineDetails(
    int ReceiptLineId, int LineNo, int OrderLineId, int ItemId, string ItemCode, decimal AcceptedQuantity, decimal RejectedQuantity,
    decimal ReceivedQuantity, string? RejectionReason, int? MovementId, decimal BilledQuantity, decimal ReturnedQuantity);

public sealed record ReceiptDetails(
    int ReceiptId, string ReceiptNo, int OrderId, string OrderNo, int LocationId, string DeliveryNoteNo, DateOnly ReceivedOn,
    int ReceivedBy, int? InspectedBy, string? Notes, string OrderStatus, IReadOnlyList<ReceiptLineDetails> Lines)
{
    /// <summary>OrderStatus in the caller's language.</summary>
    public string OrderStatusLabel => Labels.Get("purchase_order_status", OrderStatus);
}

public sealed record ReceiptSummary(int ReceiptId, string ReceiptNo, int OrderId, string OrderNo, int LocationId, string DeliveryNoteNo, DateOnly ReceivedOn);

/// <summary>
/// Records a delivery after inspection, in one transaction: the receipt, the accepted goods' RECEIPT movements and the
/// order lines' received quantities. Closes the order when every line is fully received.
/// </summary>
public sealed record PostGoodsReceipt(int OrderId, GoodsReceiptRequest Request) : ICreateCommand<ReceiptDetails>;
