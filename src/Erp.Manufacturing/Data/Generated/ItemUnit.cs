using System;
using System.Collections.Generic;

namespace Erp.Manufacturing.Data;

public partial class ItemUnit
{
    public int ItemUnitId { get; set; }

    public int ItemId { get; set; }

    public int ProductionOrderId { get; set; }

    public string SerialNumber { get; set; } = null!;

    public string Status { get; set; } = null!;

    public int? ShipmentId { get; set; }

    public virtual ProductionOrder ProductionOrder { get; set; } = null!;
}
