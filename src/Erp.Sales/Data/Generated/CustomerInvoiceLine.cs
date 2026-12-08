using System;
using System.Collections.Generic;

namespace Erp.Sales.Data;

public partial class CustomerInvoiceLine
{
    public int InvoiceLineId { get; set; }

    public int InvoiceId { get; set; }

    public int LineNo { get; set; }

    public int OrderId { get; set; }

    public int OrderLineId { get; set; }

    public int ItemId { get; set; }

    public decimal Quantity { get; set; }

    public decimal UnitPrice { get; set; }

    public decimal TaxRate { get; set; }

    public virtual CustomerInvoice CustomerInvoice { get; set; } = null!;

    public virtual SalesOrderLine SalesOrderLine { get; set; } = null!;
}
