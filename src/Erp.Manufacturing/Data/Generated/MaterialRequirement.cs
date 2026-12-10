using System;
using System.Collections.Generic;

namespace Erp.Manufacturing.Data;

public partial class MaterialRequirement
{
    public int MaterialRequirementId { get; set; }

    public int ProductionPlanLineId { get; set; }

    public int ComponentItemId { get; set; }

    public decimal GrossRequirement { get; set; }

    public DateOnly NeededByDate { get; set; }

    public virtual Item ComponentItem { get; set; } = null!;

    public virtual ProductionPlanLine ProductionPlanLine { get; set; } = null!;
}
