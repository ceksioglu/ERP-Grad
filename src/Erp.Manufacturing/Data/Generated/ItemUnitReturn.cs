using System;
using System.Collections.Generic;

namespace Erp.Manufacturing.Data;

public partial class ItemUnitReturn
{
    public int ReturnId { get; set; }

    public int ItemUnitId { get; set; }

    public int ItemId { get; set; }

    public int ShipmentId { get; set; }

    public virtual ItemUnit ItemUnit { get; set; } = null!;

    public virtual SalesReturn SalesReturn { get; set; } = null!;

    public virtual Shipment Shipment { get; set; } = null!;
}
