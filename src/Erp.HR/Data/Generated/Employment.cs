using System;
using System.Collections.Generic;

namespace Erp.HR.Data;

public partial class Employment
{
    public int EmploymentId { get; set; }

    public int EmployeeId { get; set; }

    public DateOnly HiredOn { get; set; }

    public DateOnly? LeftOn { get; set; }

    public string Status { get; set; } = null!;

    public string? LeavingReason { get; set; }

    public virtual ICollection<Assignment> Assignments { get; set; } = new List<Assignment>();

    public virtual Employee Employee { get; set; } = null!;

    public virtual ICollection<EmploymentStatusEvent> EmploymentStatusEvents { get; set; } = new List<EmploymentStatusEvent>();

    public virtual ICollection<Salary> Salaries { get; set; } = new List<Salary>();
}
