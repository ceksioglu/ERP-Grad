using System;
using System.Collections.Generic;

namespace Erp.Manufacturing.Data;

public partial class ProductionReceipt
{
    public int ProductionReceiptId { get; set; }

    public int ProductionOrderId { get; set; }

    public int ItemId { get; set; }

    public int LocationId { get; set; }

    public decimal Quantity { get; set; }

    public int MovementId { get; set; }

    public string MovementType { get; set; } = null!;

    public int? InspectedBy { get; set; }

    public string? Notes { get; set; }

    public virtual ICollection<ItemUnit> ItemUnits { get; set; } = new List<ItemUnit>();

    public virtual ProductionOrder ProductionOrder { get; set; } = null!;

    public virtual StockMovement StockMovement { get; set; } = null!;
}
