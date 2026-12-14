using System;
using System.Collections.Generic;

namespace Erp.Manufacturing.Data;

public partial class ProductionPlanLine
{
    public int ProductionPlanLineId { get; set; }

    public int ProductionPlanId { get; set; }

    public int LineNo { get; set; }

    public int ItemId { get; set; }

    public int? SalesOrderLineId { get; set; }

    public decimal PlannedQuantity { get; set; }

    public decimal AssignedQuantity { get; set; }

    public DateOnly PlannedStartDate { get; set; }

    public DateOnly PlannedFinishDate { get; set; }

    public virtual Item Item { get; set; } = null!;

    public virtual ICollection<MaterialRequirement> MaterialRequirements { get; set; } = new List<MaterialRequirement>();

    public virtual ICollection<ProductionOrder> ProductionOrders { get; set; } = new List<ProductionOrder>();

    public virtual ProductionPlan ProductionPlan { get; set; } = null!;

    public virtual SalesOrderLine? SalesOrderLine { get; set; }
}
