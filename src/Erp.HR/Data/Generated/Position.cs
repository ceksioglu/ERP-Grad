using System;
using System.Collections.Generic;

namespace Erp.HR.Data;

public partial class Position
{
    public int PositionId { get; set; }

    public string PositionCode { get; set; } = null!;

    public string PositionTitle { get; set; } = null!;

    public string? Description { get; set; }

    public bool IsActive { get; set; }

    public virtual ICollection<Assignment> Assignments { get; set; } = new List<Assignment>();
}
