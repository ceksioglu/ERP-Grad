using System;
using System.Collections.Generic;

namespace Erp.Manufacturing.Data;

public partial class Shipment
{
    public int ShipmentId { get; set; }

    public int OrderLineId { get; set; }

    public int ItemId { get; set; }

    public int LocationId { get; set; }

    public decimal Quantity { get; set; }

    public int MovementId { get; set; }

    public string MovementType { get; set; } = null!;

    public virtual ICollection<ItemUnitReturn> ItemUnitReturns { get; set; } = new List<ItemUnitReturn>();

    public virtual ICollection<ItemUnit> ItemUnits { get; set; } = new List<ItemUnit>();

    public virtual SalesOrderLine SalesOrderLine { get; set; } = null!;

    public virtual StockMovement StockMovement { get; set; } = null!;
}
