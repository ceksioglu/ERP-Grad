using System;
using System.Collections.Generic;

namespace Erp.Purchasing.Data;

public partial class GoodsReceipt
{
    public int ReceiptId { get; set; }

    public string ReceiptNo { get; set; } = null!;

    public int OrderId { get; set; }

    public int LocationId { get; set; }

    public string DeliveryNoteNo { get; set; } = null!;

    public DateOnly ReceivedOn { get; set; }

    public int ReceivedBy { get; set; }

    public int? InspectedBy { get; set; }

    public string? Notes { get; set; }

    public virtual ICollection<GoodsReceiptLine> GoodsReceiptLines { get; set; } = new List<GoodsReceiptLine>();

    public virtual Employee? InspectedByNavigation { get; set; }

    public virtual PurchaseOrder Order { get; set; } = null!;

    public virtual Employee ReceivedByNavigation { get; set; } = null!;
}
