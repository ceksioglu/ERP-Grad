using System;
using System.Collections.Generic;

namespace Erp.Purchasing.Data;

public partial class SupplierPaymentAllocation
{
    public int AllocationId { get; set; }

    public int PaymentId { get; set; }

    public int InvoiceId { get; set; }

    public int SupplierId { get; set; }

    public string CurrencyCode { get; set; } = null!;

    public decimal Amount { get; set; }

    public virtual SupplierInvoice SupplierInvoice { get; set; } = null!;

    public virtual SupplierPayment SupplierPayment { get; set; } = null!;
}
