using System;
using System.Collections.Generic;

namespace Erp.Inventory.Data;

public partial class StockLocation
{
    public int LocationId { get; set; }

    public string LocationCode { get; set; } = null!;

    public string LocationName { get; set; } = null!;

    public string LocationType { get; set; } = null!;

    public bool IsActive { get; set; }

    public virtual ICollection<StockBalance> StockBalances { get; set; } = new List<StockBalance>();

    public virtual ICollection<StockMovement> StockMovements { get; set; } = new List<StockMovement>();
}
