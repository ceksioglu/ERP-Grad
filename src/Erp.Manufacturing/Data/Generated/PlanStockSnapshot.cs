using System;
using System.Collections.Generic;

namespace Erp.Manufacturing.Data;

public partial class PlanStockSnapshot
{
    public int ProductionPlanId { get; set; }

    public int ItemId { get; set; }

    public decimal OnHandQuantity { get; set; }

    public decimal ClaimedQuantity { get; set; }

    public virtual Item Item { get; set; } = null!;

    public virtual ProductionPlan ProductionPlan { get; set; } = null!;
}
