using System;
using System.Collections.Generic;

namespace Erp.Purchasing.Data;

public partial class GoodsReceiptLine
{
    public int ReceiptLineId { get; set; }

    public int ReceiptId { get; set; }

    public int LineNo { get; set; }

    public int OrderId { get; set; }

    public int OrderLineId { get; set; }

    public int ItemId { get; set; }

    public int LocationId { get; set; }

    public decimal AcceptedQuantity { get; set; }

    public decimal RejectedQuantity { get; set; }

    public string? RejectionReason { get; set; }

    public int? MovementId { get; set; }

    public string MovementType { get; set; } = null!;

    public decimal BilledQuantity { get; set; }

    public decimal ReturnedQuantity { get; set; }

    public virtual GoodsReceipt GoodsReceipt { get; set; } = null!;

    public virtual PurchaseOrderLine PurchaseOrderLine { get; set; } = null!;

    public virtual ICollection<PurchaseReturn> PurchaseReturns { get; set; } = new List<PurchaseReturn>();

    public virtual ICollection<SupplierInvoiceLine> SupplierInvoiceLines { get; set; } = new List<SupplierInvoiceLine>();
}
