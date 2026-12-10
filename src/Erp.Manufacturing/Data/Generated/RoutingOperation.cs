using System;
using System.Collections.Generic;

namespace Erp.Manufacturing.Data;

public partial class RoutingOperation
{
    public int RoutingOperationId { get; set; }

    public int RoutingId { get; set; }

    public int OperationNo { get; set; }

    public string OperationName { get; set; } = null!;

    public int WorkCenterId { get; set; }

    public decimal SetupMinutes { get; set; }

    public decimal RunMinutesPerUnit { get; set; }

    public virtual ICollection<ProductionOrderOperation> ProductionOrderOperations { get; set; } = new List<ProductionOrderOperation>();

    public virtual Routing Routing { get; set; } = null!;

    public virtual WorkCenter WorkCenter { get; set; } = null!;
}
