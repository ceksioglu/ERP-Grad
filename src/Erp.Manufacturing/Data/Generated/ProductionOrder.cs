using System;
using System.Collections.Generic;

namespace Erp.Manufacturing.Data;

public partial class ProductionOrder
{
    public int ProductionOrderId { get; set; }

    public string OrderNo { get; set; } = null!;

    public int ProductionPlanLineId { get; set; }

    public int ItemId { get; set; }

    public int BomId { get; set; }

    public int RoutingId { get; set; }

    public decimal PlannedQuantity { get; set; }

    public decimal ReceivedQuantity { get; set; }

    public string Status { get; set; } = null!;

    public DateOnly PlannedStartDate { get; set; }

    public DateOnly PlannedFinishDate { get; set; }

    public DateOnly? ActualStartDate { get; set; }

    public DateOnly? ActualFinishDate { get; set; }

    public int ResponsibleEmployeeId { get; set; }

    public virtual Bom Bom { get; set; } = null!;

    public virtual Item Item { get; set; } = null!;

    public virtual ICollection<ItemUnit> ItemUnits { get; set; } = new List<ItemUnit>();

    public virtual ICollection<ProductionOrderComponent> ProductionOrderComponents { get; set; } = new List<ProductionOrderComponent>();

    public virtual ICollection<ProductionOrderOperation> ProductionOrderOperations { get; set; } = new List<ProductionOrderOperation>();

    public virtual ProductionPlanLine ProductionPlanLine { get; set; } = null!;

    public virtual ICollection<ProductionReceipt> ProductionReceipts { get; set; } = new List<ProductionReceipt>();

    public virtual Routing Routing { get; set; } = null!;
}
