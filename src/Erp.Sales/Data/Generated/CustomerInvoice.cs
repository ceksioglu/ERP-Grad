using System;
using System.Collections.Generic;

namespace Erp.Sales.Data;

public partial class CustomerInvoice
{
    public int InvoiceId { get; set; }

    public string InvoiceNo { get; set; } = null!;

    public int OrderId { get; set; }

    public DateOnly IssuedOn { get; set; }

    public DateOnly DueOn { get; set; }

    public decimal SubtotalAmount { get; set; }

    public decimal TaxAmount { get; set; }

    public decimal? TotalAmount { get; set; }

    public decimal PaidAmount { get; set; }

    public decimal CreditedAmount { get; set; }

    public decimal RefundedAmount { get; set; }

    public string Status { get; set; } = null!;

    public int IssuedBy { get; set; }

    public virtual ICollection<CreditNote> CreditNotes { get; set; } = new List<CreditNote>();

    public virtual ICollection<CustomerInvoiceLine> CustomerInvoiceLines { get; set; } = new List<CustomerInvoiceLine>();

    public virtual ICollection<CustomerPayment> CustomerPayments { get; set; } = new List<CustomerPayment>();

    public virtual SalesOrder Order { get; set; } = null!;
}
