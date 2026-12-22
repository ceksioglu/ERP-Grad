using System;
using System.Collections.Generic;

namespace Erp.Sales.Data;

public partial class ShipmentDocument
{
    public int DocumentId { get; set; }

    public int OrderId { get; set; }

    public int OrderLineId { get; set; }

    public int ItemId { get; set; }

    public int LocationId { get; set; }

    public decimal PreparedQuantity { get; set; }

    public int CreatedBy { get; set; }

    public int ResponsibleEmployeeId { get; set; }

    public int? ShipmentId { get; set; }

    public decimal? ActualQuantity { get; set; }

    public int? CompletedBy { get; set; }

    public DateOnly? CompletedOn { get; set; }

    public virtual SalesOrderLine SalesOrderLine { get; set; } = null!;

    public virtual Shipment? Shipment { get; set; }

    public virtual ICollection<ShipmentDocumentReassignment> ShipmentDocumentReassignments { get; set; } = new List<ShipmentDocumentReassignment>();
}
