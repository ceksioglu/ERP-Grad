using System;
using System.Collections.Generic;

namespace Erp.Sales.Data;

public partial class SalesOrder
{
    public int OrderId { get; set; }

    public string OrderNo { get; set; } = null!;

    public int CustomerId { get; set; }

    public DateOnly OrderedOn { get; set; }

    public string CurrencyCode { get; set; } = null!;

    public string Status { get; set; } = null!;

    public int CreatedBy { get; set; }

    public virtual Customer Customer { get; set; } = null!;

    public virtual ICollection<CustomerInvoice> CustomerInvoices { get; set; } = new List<CustomerInvoice>();

    public virtual ICollection<SalesOrderLine> SalesOrderLines { get; set; } = new List<SalesOrderLine>();
}
