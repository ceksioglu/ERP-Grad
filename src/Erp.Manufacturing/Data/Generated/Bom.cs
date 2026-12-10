using System;
using System.Collections.Generic;

namespace Erp.Manufacturing.Data;

public partial class Bom
{
    public int BomId { get; set; }

    public int ItemId { get; set; }

    public string Revision { get; set; } = null!;

    public string Status { get; set; } = null!;

    public decimal BaseQuantity { get; set; }

    public DateOnly EffectiveFrom { get; set; }

    public DateOnly? EffectiveTo { get; set; }

    public int? ApprovedBy { get; set; }

    public virtual ICollection<BomLine> BomLines { get; set; } = new List<BomLine>();

    public virtual Item Item { get; set; } = null!;

    public virtual ICollection<ProductionOrder> ProductionOrders { get; set; } = new List<ProductionOrder>();
}
