using System;
using System.Collections.Generic;

namespace Erp.Manufacturing.Data;

public partial class ProductionPlan
{
    public int ProductionPlanId { get; set; }

    public string PlanNo { get; set; } = null!;

    public string PlanName { get; set; } = null!;

    public DateOnly PeriodStart { get; set; }

    public DateOnly PeriodEnd { get; set; }

    public string Status { get; set; } = null!;

    public int CreatedBy { get; set; }

    public int? ApprovedBy { get; set; }

    public DateTime CreatedAt { get; set; }

    public virtual ICollection<PlanStockSnapshot> PlanStockSnapshots { get; set; } = new List<PlanStockSnapshot>();

    public virtual ICollection<ProductionPlanLine> ProductionPlanLines { get; set; } = new List<ProductionPlanLine>();
}
