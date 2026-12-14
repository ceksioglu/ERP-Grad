using System;
using System.Collections.Generic;

namespace Erp.Manufacturing.Data;

public partial class ProductionOrderComponent
{
    public int ProductionOrderComponentId { get; set; }

    public int ProductionOrderId { get; set; }

    public int BomId { get; set; }

    public int ComponentItemId { get; set; }

    public decimal RequiredQuantity { get; set; }

    public decimal IssuedQuantity { get; set; }

    public virtual BomLine BomLine { get; set; } = null!;

    public virtual ICollection<MaterialMovement> MaterialMovements { get; set; } = new List<MaterialMovement>();

    public virtual ProductionOrder ProductionOrder { get; set; } = null!;
}
