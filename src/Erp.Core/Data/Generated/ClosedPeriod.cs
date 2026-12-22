using System;
using System.Collections.Generic;

namespace Erp.Core.Data;

public partial class ClosedPeriod
{
    public int ClosedPeriodId { get; set; }

    public DateOnly ClosedThrough { get; set; }

    public int ClosedBy { get; set; }

    public DateTime ClosedAt { get; set; }

    public virtual Employee ClosedByNavigation { get; set; } = null!;
}
