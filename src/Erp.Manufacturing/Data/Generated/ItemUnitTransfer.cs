using System;
using System.Collections.Generic;

namespace Erp.Manufacturing.Data;

public partial class ItemUnitTransfer
{
    public int TransferId { get; set; }

    public int ItemUnitId { get; set; }

    public int ItemId { get; set; }

    public virtual ItemUnit ItemUnit { get; set; } = null!;

    public virtual StockTransfer StockTransfer { get; set; } = null!;
}
