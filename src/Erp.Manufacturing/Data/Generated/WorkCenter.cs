using System;
using System.Collections.Generic;

namespace Erp.Manufacturing.Data;

public partial class WorkCenter
{
    public int WorkCenterId { get; set; }

    public string WorkCenterCode { get; set; } = null!;

    public string WorkCenterName { get; set; } = null!;

    public int DepartmentId { get; set; }

    public decimal CapacityHoursPerDay { get; set; }

    public decimal? HourlyRate { get; set; }

    public bool IsActive { get; set; }

    public virtual Department Department { get; set; } = null!;

    public virtual ICollection<RoutingOperation> RoutingOperations { get; set; } = new List<RoutingOperation>();
}
