using System;
using System.Collections.Generic;

namespace Erp.Purchasing.Data;

public partial class PurchaseOrder
{
    public int OrderId { get; set; }

    public string OrderNo { get; set; } = null!;

    public int SupplierId { get; set; }

    public DateOnly OrderedOn { get; set; }

    public DateOnly ExpectedOn { get; set; }

    public int PaymentTermsDays { get; set; }

    public string CurrencyCode { get; set; } = null!;

    public string Status { get; set; } = null!;

    public int CreatedBy { get; set; }

    public int? ApprovedBy { get; set; }

    public string? ShippingAddress { get; set; }

    public string? Notes { get; set; }

    public virtual Employee? ApprovedByNavigation { get; set; }

    public virtual Employee CreatedByNavigation { get; set; } = null!;

    public virtual ICollection<GoodsReceipt> GoodsReceipts { get; set; } = new List<GoodsReceipt>();

    public virtual ICollection<PurchaseOrderLine> PurchaseOrderLines { get; set; } = new List<PurchaseOrderLine>();

    public virtual Supplier Supplier { get; set; } = null!;

    public virtual ICollection<SupplierInvoice> SupplierInvoices { get; set; } = new List<SupplierInvoice>();
}
