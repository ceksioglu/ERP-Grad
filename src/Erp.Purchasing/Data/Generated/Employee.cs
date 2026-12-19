using System;
using System.Collections.Generic;

namespace Erp.Purchasing.Data;

public partial class Employee
{
    public int EmployeeId { get; set; }

    public string EmployeeNo { get; set; } = null!;

    public string FirstName { get; set; } = null!;

    public string LastName { get; set; } = null!;

    public string? Email { get; set; }

    public string? Phone { get; set; }

    public bool IsActive { get; set; }

    public virtual ICollection<GoodsReceipt> GoodsReceiptInspectedByNavigations { get; set; } = new List<GoodsReceipt>();

    public virtual ICollection<GoodsReceipt> GoodsReceiptReceivedByNavigations { get; set; } = new List<GoodsReceipt>();

    public virtual ICollection<PurchaseOrder> PurchaseOrderApprovedByNavigations { get; set; } = new List<PurchaseOrder>();

    public virtual ICollection<PurchaseOrder> PurchaseOrderCreatedByNavigations { get; set; } = new List<PurchaseOrder>();

    public virtual ICollection<PurchaseRequisition> PurchaseRequisitionApprovedByNavigations { get; set; } = new List<PurchaseRequisition>();

    public virtual ICollection<PurchaseRequisition> PurchaseRequisitionRequestedByNavigations { get; set; } = new List<PurchaseRequisition>();

    public virtual ICollection<SupplierCreditNote> SupplierCreditNotes { get; set; } = new List<SupplierCreditNote>();

    public virtual ICollection<SupplierInvoice> SupplierInvoiceApprovedByNavigations { get; set; } = new List<SupplierInvoice>();

    public virtual ICollection<SupplierInvoice> SupplierInvoiceRecordedByNavigations { get; set; } = new List<SupplierInvoice>();

    public virtual ICollection<SupplierPayment> SupplierPayments { get; set; } = new List<SupplierPayment>();
}
