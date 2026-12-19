using System;
using System.Collections.Generic;

namespace Erp.Manufacturing.Data;

public partial class SalesOrder
{
    public int OrderId { get; set; }

    public string OrderNo { get; set; } = null!;

    public int CustomerId { get; set; }

    public DateOnly OrderedOn { get; set; }

    public string CurrencyCode { get; set; } = null!;

    public string Status { get; set; } = null!;

    public int CreatedBy { get; set; }

    public virtual ICollection<SalesOrderLine> SalesOrderLines { get; set; } = new List<SalesOrderLine>();
}
