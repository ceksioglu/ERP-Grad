using System;
using System.Collections.Generic;

namespace Erp.Manufacturing.Data;

public partial class Department
{
    public int DepartmentId { get; set; }

    public string DepartmentCode { get; set; } = null!;

    public string DepartmentName { get; set; } = null!;

    public string? Description { get; set; }

    public string? Location { get; set; }

    public int? ParentDepartmentId { get; set; }

    public bool IsActive { get; set; }

    public virtual ICollection<Department> InverseParentDepartment { get; set; } = new List<Department>();

    public virtual Department? ParentDepartment { get; set; }

    public virtual ICollection<WorkCenter> WorkCenters { get; set; } = new List<WorkCenter>();
}
