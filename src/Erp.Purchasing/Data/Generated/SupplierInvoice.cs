using System;
using System.Collections.Generic;

namespace Erp.Purchasing.Data;

public partial class SupplierInvoice
{
    public int InvoiceId { get; set; }

    public string InvoiceNo { get; set; } = null!;

    public int OrderId { get; set; }

    public int SupplierId { get; set; }

    public string CurrencyCode { get; set; } = null!;

    public DateOnly IssuedOn { get; set; }

    public DateOnly DueOn { get; set; }

    public decimal SubtotalAmount { get; set; }

    public decimal TaxAmount { get; set; }

    public decimal? TotalAmount { get; set; }

    public decimal PaidAmount { get; set; }

    public decimal CreditedAmount { get; set; }

    public decimal RefundedAmount { get; set; }

    public string Status { get; set; } = null!;

    public int RecordedBy { get; set; }

    public int? ApprovedBy { get; set; }

    public virtual Employee? ApprovedByNavigation { get; set; }

    public virtual PurchaseOrder PurchaseOrder { get; set; } = null!;

    public virtual Employee RecordedByNavigation { get; set; } = null!;

    public virtual ICollection<SupplierCreditNote> SupplierCreditNotes { get; set; } = new List<SupplierCreditNote>();

    public virtual ICollection<SupplierInvoiceLine> SupplierInvoiceLines { get; set; } = new List<SupplierInvoiceLine>();

    public virtual ICollection<SupplierPaymentAllocation> SupplierPaymentAllocations { get; set; } = new List<SupplierPaymentAllocation>();
}
