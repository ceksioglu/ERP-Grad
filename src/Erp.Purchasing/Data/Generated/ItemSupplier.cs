using System;
using System.Collections.Generic;

namespace Erp.Purchasing.Data;

public partial class ItemSupplier
{
    public int ItemId { get; set; }

    public int SupplierId { get; set; }

    public string? SupplierItemCode { get; set; }

    public decimal UnitPrice { get; set; }

    public string CurrencyCode { get; set; } = null!;

    public int? LeadTimeDays { get; set; }

    public decimal? MinOrderQuantity { get; set; }

    public bool IsPreferred { get; set; }

    public virtual Item Item { get; set; } = null!;

    public virtual Supplier Supplier { get; set; } = null!;
}
