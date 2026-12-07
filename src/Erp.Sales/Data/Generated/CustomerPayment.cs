using System;
using System.Collections.Generic;

namespace Erp.Sales.Data;

public partial class CustomerPayment
{
    public int PaymentId { get; set; }

    public string PaymentNo { get; set; } = null!;

    public int InvoiceId { get; set; }

    public string PaymentType { get; set; } = null!;

    public DateOnly PaidOn { get; set; }

    public decimal Amount { get; set; }

    public int RecordedBy { get; set; }

    public int? ReversesPaymentId { get; set; }

    public virtual CustomerPayment? CustomerPaymentNavigation { get; set; }

    public virtual ICollection<CustomerPayment> InverseCustomerPaymentNavigation { get; set; } = new List<CustomerPayment>();

    public virtual CustomerInvoice Invoice { get; set; } = null!;
}
