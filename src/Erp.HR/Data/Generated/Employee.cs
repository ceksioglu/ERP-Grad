using System;
using System.Collections.Generic;

namespace Erp.HR.Data;

public partial class Employee
{
    public int EmployeeId { get; set; }

    public string EmployeeNo { get; set; } = null!;

    public string FirstName { get; set; } = null!;

    public string LastName { get; set; } = null!;

    public string? Email { get; set; }

    public string? Phone { get; set; }

    public bool IsActive { get; set; }

    public virtual ICollection<EmploymentStatusEvent> EmploymentStatusEvents { get; set; } = new List<EmploymentStatusEvent>();

    public virtual ICollection<Employment> Employments { get; set; } = new List<Employment>();
}
