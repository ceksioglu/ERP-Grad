using System;
using System.Collections.Generic;

namespace Erp.Sales.Data;

public partial class CreditNote
{
    public int CreditNoteId { get; set; }

    public string CreditNoteNo { get; set; } = null!;

    public int InvoiceId { get; set; }

    public int OrderId { get; set; }

    public DateOnly IssuedOn { get; set; }

    public string Reason { get; set; } = null!;

    public decimal SubtotalAmount { get; set; }

    public decimal TaxAmount { get; set; }

    public int IssuedBy { get; set; }

    public int? ReversesCreditNoteId { get; set; }

    public virtual CreditNote? CreditNoteNavigation { get; set; }

    public virtual CustomerInvoice CustomerInvoice { get; set; } = null!;

    public virtual ICollection<CreditNote> InverseCreditNoteNavigation { get; set; } = new List<CreditNote>();

    public virtual ICollection<SalesReturn> SalesReturns { get; set; } = new List<SalesReturn>();
}
