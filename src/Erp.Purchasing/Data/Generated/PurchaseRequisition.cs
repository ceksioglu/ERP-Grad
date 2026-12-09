using System;
using System.Collections.Generic;

namespace Erp.Purchasing.Data;

public partial class PurchaseRequisition
{
    public int RequisitionId { get; set; }

    public string RequisitionNo { get; set; } = null!;

    public int DepartmentId { get; set; }

    public int? ProductionPlanId { get; set; }

    public int RequestedBy { get; set; }

    public DateOnly RequestedOn { get; set; }

    public DateOnly RequiredBy { get; set; }

    public string Priority { get; set; } = null!;

    public string Status { get; set; } = null!;

    public int? ApprovedBy { get; set; }

    public string? Notes { get; set; }

    public virtual Employee? ApprovedByNavigation { get; set; }

    public virtual Department Department { get; set; } = null!;

    public virtual ICollection<PurchaseRequisitionLine> PurchaseRequisitionLines { get; set; } = new List<PurchaseRequisitionLine>();

    public virtual Employee RequestedByNavigation { get; set; } = null!;
}
