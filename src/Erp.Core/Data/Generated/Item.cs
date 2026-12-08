using System;
using System.Collections.Generic;

namespace Erp.Core.Data;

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

    public virtual ItemCategory CategoryCodeNavigation { get; set; } = null!;

    public virtual UnitOfMeasure UnitCodeNavigation { get; set; } = null!;
}
