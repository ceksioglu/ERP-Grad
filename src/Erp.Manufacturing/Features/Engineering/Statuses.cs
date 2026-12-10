using Erp.Shared.Resources;

namespace Erp.Manufacturing.Features.Engineering;

/// <summary>The statuses BOMs and routings share. Only drafts change; production uses approved ones.</summary>
internal static class EngineeringStatus
{
    public const string Draft = "DRAFT";
    public const string Approved = "APPROVED";
    public const string Obsolete = "OBSOLETE";

    /// <summary>The status in the caller's language.</summary>
    public static string Label(string status) => Labels.Get("engineering_status", status);
}

/// <summary>Statuses of production orders.</summary>
internal static class ProductionOrderStatus
{
    /// <summary>Orders that haven't finished: they still need their BOM and routing (MFG-9).</summary>
    public static readonly string[] Unfinished = ["PLANNED", "RELEASED", "IN_PROGRESS"];
}
