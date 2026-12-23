using System;
using System.Collections.Generic;

namespace Erp.HR.Data;

public partial class Assignment
{
    public int AssignmentId { get; set; }

    public int EmploymentId { get; set; }

    public int DepartmentId { get; set; }

    public int PositionId { get; set; }

    public int? SupervisorAssignmentId { get; set; }

    public DateOnly StartsOn { get; set; }

    public DateOnly? EndsOn { get; set; }

    public virtual Department Department { get; set; } = null!;

    public virtual Employment Employment { get; set; } = null!;

    public virtual ICollection<Assignment> InverseSupervisorAssignment { get; set; } = new List<Assignment>();

    public virtual Position Position { get; set; } = null!;

    public virtual Assignment? SupervisorAssignment { get; set; }
}
