using System;
using System.Collections.Generic;

namespace Erp.HR.Data;

public partial class EmploymentStatusEvent
{
    public int StatusEventId { get; set; }

    public int EmploymentId { get; set; }

    public int ActorEmployeeId { get; set; }

    public DateTime OccurredAt { get; set; }

    public string PreviousStatus { get; set; } = null!;

    public string NewStatus { get; set; } = null!;

    public virtual Employee ActorEmployee { get; set; } = null!;

    public virtual Employment Employment { get; set; } = null!;
}
