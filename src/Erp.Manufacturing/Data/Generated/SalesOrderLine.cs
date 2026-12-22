using System;
using System.Collections.Generic;

namespace Erp.Manufacturing.Data;

public partial class SalesOrderLine
{
    public int OrderLineId { get; set; }

    public int OrderId { get; set; }

    public int LineNo { get; set; }

    public int ItemId { get; set; }

    public decimal Quantity { get; set; }

    public decimal UnitPrice { get; set; }

    public decimal TaxRate { get; set; }

    public decimal PlannedQuantity { get; set; }

    public decimal ShippedQuantity { get; set; }

    public decimal ReturnedQuantity { get; set; }

    public decimal InvoicedQuantity { get; set; }

    public virtual Item Item { get; set; } = null!;

    public virtual SalesOrder Order { get; set; } = null!;

    public virtual ICollection<ProductionPlanLine> ProductionPlanLines { get; set; } = new List<ProductionPlanLine>();

    public virtual ICollection<SalesReturn> SalesReturns { get; set; } = new List<SalesReturn>();

    public virtual ICollection<Shipment> Shipments { get; set; } = new List<Shipment>();
}
