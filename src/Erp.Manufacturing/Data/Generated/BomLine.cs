using System;
using System.Collections.Generic;

namespace Erp.Manufacturing.Data;

public partial class BomLine
{
    public int BomLineId { get; set; }

    public int BomId { get; set; }

    public int LineNo { get; set; }

    public int ComponentItemId { get; set; }

    public decimal QuantityPer { get; set; }

    public decimal ScrapPercent { get; set; }

    public virtual Bom Bom { get; set; } = null!;

    public virtual Item ComponentItem { get; set; } = null!;

    public virtual ICollection<ProductionOrderComponent> ProductionOrderComponents { get; set; } = new List<ProductionOrderComponent>();
}
