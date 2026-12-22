using System;
using System.Collections.Generic;

namespace Erp.Manufacturing.Data;

public partial class StockTransfer
{
    public int TransferId { get; set; }

    public int ItemId { get; set; }

    public decimal Quantity { get; set; }

    public int FromLocationId { get; set; }

    public int ToLocationId { get; set; }

    public int OutMovementId { get; set; }

    public string OutType { get; set; } = null!;

    public int InMovementId { get; set; }

    public string InType { get; set; } = null!;

    public virtual ICollection<ItemUnitTransfer> ItemUnitTransfers { get; set; } = new List<ItemUnitTransfer>();

    public virtual StockMovement StockMovement { get; set; } = null!;

    public virtual StockMovement StockMovementNavigation { get; set; } = null!;
}
