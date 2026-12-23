using System;
using System.Collections.Generic;

namespace Erp.HR.Data;

public partial class Salary
{
    public int EmploymentId { get; set; }

    public DateOnly StartsOn { get; set; }

    public decimal MonthlySalary { get; set; }

    public virtual Employment Employment { get; set; } = null!;
}
