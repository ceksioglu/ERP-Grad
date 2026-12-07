using System;
using System.Collections.Generic;

namespace Erp.Inventory.Data;

public partial class MovementType
{
    public string MovementType1 { get; set; } = null!;

    public string TypeName { get; set; } = null!;

    public short Direction { get; set; }

    public virtual ICollection<StockMovement> StockMovementMovementType1s { get; set; } = new List<StockMovement>();

    public virtual ICollection<StockMovement> StockMovementMovementTypeNavigations { get; set; } = new List<StockMovement>();
}
