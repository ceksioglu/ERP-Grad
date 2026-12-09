using System;
using System.Collections.Generic;

namespace Erp.Purchasing.Data;

public partial class PurchaseOrderLine
{
    public int OrderLineId { get; set; }

    public int OrderId { get; set; }

    public int LineNo { get; set; }

    public int? RequisitionLineId { get; set; }

    public int ItemId { get; set; }

    public decimal Quantity { get; set; }

    public decimal UnitPrice { get; set; }

    public decimal ReceivedQuantity { get; set; }

    public virtual ICollection<GoodsReceiptLine> GoodsReceiptLines { get; set; } = new List<GoodsReceiptLine>();

    public virtual Item Item { get; set; } = null!;

    public virtual PurchaseOrder Order { get; set; } = null!;

    public virtual PurchaseRequisitionLine? PurchaseRequisitionLine { get; set; }
}
