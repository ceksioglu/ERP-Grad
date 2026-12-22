using System;
using System.Collections.Generic;

namespace Erp.Manufacturing.Data;

public partial class SalesReturn
{
    public int ReturnId { get; set; }

    public int CreditNoteId { get; set; }

    public int OrderId { get; set; }

    public int OrderLineId { get; set; }

    public int ItemId { get; set; }

    public int LocationId { get; set; }

    public decimal Quantity { get; set; }

    public int MovementId { get; set; }

    public string MovementType { get; set; } = null!;

    public virtual ICollection<ItemUnitReturn> ItemUnitReturns { get; set; } = new List<ItemUnitReturn>();

    public virtual SalesOrderLine SalesOrderLine { get; set; } = null!;

    public virtual StockMovement StockMovement { get; set; } = null!;
}
