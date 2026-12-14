using System;
using System.Collections.Generic;

namespace Erp.Manufacturing.Data;

public partial class ProductionOrderOperation
{
    public int ProductionOrderOperationId { get; set; }

    public int ProductionOrderId { get; set; }

    public int RoutingId { get; set; }

    public int RoutingOperationId { get; set; }

    public decimal PlannedSetupMinutes { get; set; }

    public decimal PlannedRunMinutes { get; set; }

    public string Status { get; set; } = null!;

    public int? OperatorId { get; set; }

    public virtual ProductionOrder ProductionOrder { get; set; } = null!;

    public virtual RoutingOperation RoutingOperation { get; set; } = null!;
}
