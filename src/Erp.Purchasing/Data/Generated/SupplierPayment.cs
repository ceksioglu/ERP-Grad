using System;
using System.Collections.Generic;

namespace Erp.Purchasing.Data;

public partial class SupplierPayment
{
    public int PaymentId { get; set; }

    public string PaymentNo { get; set; } = null!;

    public int SupplierId { get; set; }

    public string PaymentType { get; set; } = null!;

    public DateOnly PaidOn { get; set; }

    public string PaymentMethod { get; set; } = null!;

    public string? BankReference { get; set; }

    public string CurrencyCode { get; set; } = null!;

    public decimal Amount { get; set; }

    public decimal AllocatedAmount { get; set; }

    public int RecordedBy { get; set; }

    public int? ReversesPaymentId { get; set; }

    public virtual ICollection<SupplierPayment> InverseSupplierPaymentNavigation { get; set; } = new List<SupplierPayment>();

    public virtual Employee RecordedByNavigation { get; set; } = null!;

    public virtual Supplier Supplier { get; set; } = null!;

    public virtual ICollection<SupplierPaymentAllocation> SupplierPaymentAllocations { get; set; } = new List<SupplierPaymentAllocation>();

    public virtual SupplierPayment? SupplierPaymentNavigation { get; set; }
}
