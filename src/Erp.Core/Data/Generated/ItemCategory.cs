using System;
using System.Collections.Generic;

namespace Erp.Core.Data;

public partial class ItemCategory
{
    public string CategoryCode { get; set; } = null!;

    public string CategoryName { get; set; } = null!;

    public virtual ICollection<Item> Items { get; set; } = new List<Item>();
}
