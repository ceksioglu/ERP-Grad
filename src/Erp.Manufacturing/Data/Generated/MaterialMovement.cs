using System;
using System.Collections.Generic;

namespace Erp.Manufacturing.Data;

public partial class MaterialMovement
{
    public int MaterialMovementId { get; set; }

    public int ProductionOrderId { get; set; }

    public int ComponentItemId { get; set; }

    public int LocationId { get; set; }

    public decimal Quantity { get; set; }

    public int MovementId { get; set; }

    public string MovementType { get; set; } = null!;

    public virtual ProductionOrderComponent ProductionOrderComponent { get; set; } = null!;

    public virtual StockMovement StockMovement { get; set; } = null!;
}
