using System;
using System.Collections.Generic;

namespace Erp.Purchasing.Data;

public partial class PurchaseRequisitionLine
{
    public int RequisitionLineId { get; set; }

    public int RequisitionId { get; set; }

    public int LineNo { get; set; }

    public int ItemId { get; set; }

    public decimal Quantity { get; set; }

    public decimal? EstimatedUnitCost { get; set; }

    public virtual Item Item { get; set; } = null!;

    public virtual ICollection<PurchaseOrderLine> PurchaseOrderLines { get; set; } = new List<PurchaseOrderLine>();

    public virtual PurchaseRequisition Requisition { get; set; } = null!;
}
