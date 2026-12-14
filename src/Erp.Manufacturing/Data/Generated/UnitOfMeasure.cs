using System;
using System.Collections.Generic;

namespace Erp.Manufacturing.Data;

public partial class UnitOfMeasure
{
    public string UnitCode { get; set; } = null!;

    public string UnitName { get; set; } = null!;

    public bool AllowsFractions { get; set; }

    public virtual ICollection<Item> Items { get; set; } = new List<Item>();
}
