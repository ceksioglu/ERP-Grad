using System;
using System.Collections.Generic;

namespace Erp.Sales.Data;

public partial class ShipmentDocumentReassignment
{
    public int ReassignmentId { get; set; }

    public int DocumentId { get; set; }

    public int PreviousEmployeeId { get; set; }

    public int NewEmployeeId { get; set; }

    public int ChangedBy { get; set; }

    public DateTime ChangedAt { get; set; }

    public virtual ShipmentDocument Document { get; set; } = null!;
}
