using System;
using System.Collections.Generic;

namespace Erp.Manufacturing.Data;

public partial class Routing
{
    public int RoutingId { get; set; }

    public int ItemId { get; set; }

    public string Revision { get; set; } = null!;

    public string Status { get; set; } = null!;

    public virtual Item Item { get; set; } = null!;

    public virtual ICollection<ProductionOrder> ProductionOrders { get; set; } = new List<ProductionOrder>();

    public virtual ICollection<RoutingOperation> RoutingOperations { get; set; } = new List<RoutingOperation>();
}
