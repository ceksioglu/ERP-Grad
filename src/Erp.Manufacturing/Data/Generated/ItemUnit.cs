using System;
using System.Collections.Generic;

namespace Erp.Manufacturing.Data;

public partial class ItemUnit
{
    public int ItemUnitId { get; set; }

    public int ItemId { get; set; }

    public int ProductionOrderId { get; set; }

    public string SerialNumber { get; set; } = null!;

    public string Status { get; set; } = null!;

    public int? ShipmentId { get; set; }

    public int? ProductionReceiptId { get; set; }

    public int? LocationId { get; set; }

    public DateOnly? LocatedSince { get; set; }

    public virtual ICollection<ItemUnitReturn> ItemUnitReturns { get; set; } = new List<ItemUnitReturn>();

    public virtual ICollection<ItemUnitTransfer> ItemUnitTransfers { get; set; } = new List<ItemUnitTransfer>();

    public virtual StockLocation? Location { get; set; }

    public virtual ProductionOrder ProductionOrder { get; set; } = null!;

    public virtual ProductionReceipt? ProductionReceipt { get; set; }

    public virtual Shipment? Shipment { get; set; }
}
