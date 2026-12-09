using System;
using System.Collections.Generic;

namespace Erp.Purchasing.Data;

public partial class SupplierInvoiceLine
{
    public int InvoiceLineId { get; set; }

    public int InvoiceId { get; set; }

    public int LineNo { get; set; }

    public int OrderId { get; set; }

    public int ReceiptLineId { get; set; }

    public int ItemId { get; set; }

    public decimal Quantity { get; set; }

    public decimal UnitPrice { get; set; }

    public decimal TaxRate { get; set; }

    public virtual GoodsReceiptLine GoodsReceiptLine { get; set; } = null!;

    public virtual SupplierInvoice SupplierInvoice { get; set; } = null!;
}
