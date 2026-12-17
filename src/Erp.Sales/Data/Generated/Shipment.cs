using System;
using System.Collections.Generic;

namespace Erp.Sales.Data;

public partial class Shipment
{
    public int ShipmentId { get; set; }

    public int OrderLineId { get; set; }

    public int ItemId { get; set; }

    public int LocationId { get; set; }

    public decimal Quantity { get; set; }

    public int MovementId { get; set; }

    public string MovementType { get; set; } = null!;

    public virtual SalesOrderLine SalesOrderLine { get; set; } = null!;

    public virtual ShipmentDocument? ShipmentDocument { get; set; }

    public virtual StockMovement StockMovement { get; set; } = null!;
}
