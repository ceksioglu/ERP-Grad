using System;
using System.Collections.Generic;

namespace Erp.Purchasing.Data;

public partial class SupplierCreditNote
{
    public int CreditNoteId { get; set; }

    public string CreditNoteNo { get; set; } = null!;

    public int InvoiceId { get; set; }

    public int OrderId { get; set; }

    public DateOnly IssuedOn { get; set; }

    public string Reason { get; set; } = null!;

    public decimal SubtotalAmount { get; set; }

    public decimal TaxAmount { get; set; }

    public int RecordedBy { get; set; }

    public int? ReversesCreditNoteId { get; set; }

    public int SupplierId { get; set; }

    public virtual ICollection<SupplierCreditNote> InverseSupplierCreditNoteNavigation { get; set; } = new List<SupplierCreditNote>();

    public virtual ICollection<PurchaseReturn> PurchaseReturns { get; set; } = new List<PurchaseReturn>();

    public virtual Employee RecordedByNavigation { get; set; } = null!;

    public virtual SupplierCreditNote? SupplierCreditNoteNavigation { get; set; }

    public virtual SupplierInvoice SupplierInvoice { get; set; } = null!;
}
