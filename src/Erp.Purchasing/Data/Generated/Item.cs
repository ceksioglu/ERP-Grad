using System;
using System.Collections.Generic;

namespace Erp.Purchasing.Data;

public partial class Item
{
    public int ItemId { get; set; }

    public string ItemCode { get; set; } = null!;

    public string ItemName { get; set; } = null!;

    public string? Description { get; set; }

    public string CategoryCode { get; set; } = null!;

    public string UnitCode { get; set; } = null!;

    public bool IsPurchasable { get; set; }

    public bool IsManufacturable { get; set; }

    public bool IsConsumable { get; set; }

    public bool IsSellable { get; set; }

    public bool IsSerialized { get; set; }

    public decimal? StandardCost { get; set; }

    public decimal? ListPrice { get; set; }

    public decimal? ReorderLevel { get; set; }

    public int? LeadTimeDays { get; set; }

    public bool IsActive { get; set; }

    public virtual ItemSupplier? ItemSupplier { get; set; }

    public virtual ICollection<PurchaseOrderLine> PurchaseOrderLines { get; set; } = new List<PurchaseOrderLine>();

    public virtual ICollection<PurchaseRequisitionLine> PurchaseRequisitionLines { get; set; } = new List<PurchaseRequisitionLine>();
}
