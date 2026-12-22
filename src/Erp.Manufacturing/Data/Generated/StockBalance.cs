using System;
using System.Collections.Generic;

namespace Erp.Manufacturing.Data;

public partial class StockBalance
{
    public int LocationId { get; set; }

    public int ItemId { get; set; }

    public decimal QuantityOnHand { get; set; }

    public virtual Item Item { get; set; } = null!;

    public virtual StockLocation Location { get; set; } = null!;
}
