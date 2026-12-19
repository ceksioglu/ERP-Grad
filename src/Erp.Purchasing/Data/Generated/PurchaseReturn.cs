using System;
using System.Collections.Generic;

namespace Erp.Purchasing.Data;

public partial class PurchaseReturn
{
    public int ReturnId { get; set; }

    public int OrderId { get; set; }

    public int ReceiptLineId { get; set; }

    public int ItemId { get; set; }

    public int LocationId { get; set; }

    public decimal Quantity { get; set; }

    public int MovementId { get; set; }

    public string MovementType { get; set; } = null!;

    public string Reason { get; set; } = null!;

    public int? CreditNoteId { get; set; }

    public virtual GoodsReceiptLine GoodsReceiptLine { get; set; } = null!;

    public virtual SupplierCreditNote? SupplierCreditNote { get; set; }
}
