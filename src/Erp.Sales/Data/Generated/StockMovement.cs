using System;
using System.Collections.Generic;

namespace Erp.Sales.Data;

public partial class StockMovement
{
    public int MovementId { get; set; }

    public string MovementType { get; set; } = null!;

    public int LocationId { get; set; }

    public int ItemId { get; set; }

    public decimal Quantity { get; set; }

    public DateOnly MovedOn { get; set; }

    public int RecordedBy { get; set; }

    public DateTime RecordedAt { get; set; }

    public string? Reason { get; set; }

    public int? ReversesMovementId { get; set; }

    public short? Direction { get; set; }

    public short? ReversesDirection { get; set; }

    public virtual ICollection<StockMovement> InverseStockMovementNavigation { get; set; } = new List<StockMovement>();

    public virtual Item Item { get; set; } = null!;

    public virtual ICollection<SalesReturn> SalesReturns { get; set; } = new List<SalesReturn>();

    public virtual ICollection<Shipment> Shipments { get; set; } = new List<Shipment>();

    public virtual StockMovement? StockMovementNavigation { get; set; }
}
