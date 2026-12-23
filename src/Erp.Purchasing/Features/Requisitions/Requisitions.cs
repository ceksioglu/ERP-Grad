using System.ComponentModel.DataAnnotations;
using Erp.Shared.Commands;
using Erp.Shared.Resources;

namespace Erp.Purchasing.Features.Requisitions;

/// <param name="ItemId">What to buy: an active, purchasable item (PUR-1).</param>
/// <param name="Quantity">How much, in the item's unit; whole for items counted in pieces (CORE-6).</param>
/// <param name="EstimatedUnitCost">The expected price per unit, if known.</param>
public sealed record RequisitionLineRequest(
    [Required] int? ItemId,
    [Range(typeof(decimal), "0.001", "999999999.999")] decimal Quantity,
    [Range(typeof(decimal), "0", "9999999999.99")] decimal? EstimatedUnitCost = null);

/// <param name="DepartmentId">The department that needs the goods.</param>
/// <param name="RequiredBy">When they're needed: today or later.</param>
/// <param name="Priority">LOW, MEDIUM (the default), HIGH or URGENT.</param>
/// <param name="Notes">Free text.</param>
/// <param name="Lines">The items, optional: lines can be added to the draft later.</param>
public sealed record RequisitionRequest(
    [Required] int? DepartmentId,
    [Required] DateOnly? RequiredBy,
    [RegularExpression("^(LOW|MEDIUM|HIGH|URGENT)$")] string? Priority = null,
    [StringLength(2000)] string? Notes = null,
    IReadOnlyList<RequisitionLineRequest>? Lines = null);

/// <summary>A requisition line, with the order it's on: one that isn't cancelled, or empty while the line can be ordered.</summary>
public sealed record RequisitionLineDetails(
    int RequisitionLineId, int LineNo, int ItemId, string ItemCode, string ItemName, decimal Quantity, decimal? EstimatedUnitCost,
    int? OrderId, string? OrderNo);

public sealed record RequisitionDetails(
    int RequisitionId,
    string RequisitionNo,
    int DepartmentId,
    int? ProductionPlanId,
    int RequestedBy,
    DateOnly RequestedOn,
    DateOnly RequiredBy,
    string Priority,
    string Status,
    int? ApprovedBy,
    string? Notes,
    IReadOnlyList<RequisitionLineDetails> Lines)
{
    /// <summary>Priority in the caller's language.</summary>
    public string PriorityLabel => Labels.Get("requisition_priority", Priority);

    /// <summary>Status in the caller's language.</summary>
    public string StatusLabel => Labels.Get("purchase_requisition_status", Status);
}

public sealed record RequisitionSummary(int RequisitionId, string RequisitionNo, int DepartmentId, DateOnly RequestedOn, DateOnly RequiredBy, string Priority, string Status)
{
    /// <summary>Priority in the caller's language.</summary>
    public string PriorityLabel => Labels.Get("requisition_priority", Priority);

    /// <summary>Status in the caller's language.</summary>
    public string StatusLabel => Labels.Get("purchase_requisition_status", Status);
}

/// <summary>Creates a draft requisition, requested today by the caller.</summary>
public sealed record CreateRequisition(int DepartmentId, DateOnly RequiredBy, string Priority, string? Notes, IReadOnlyList<RequisitionLineRequest> Lines)
    : ICreateCommand<RequisitionDetails>;

/// <summary>Adds a line to a draft requisition.</summary>
public sealed record AddRequisitionLine(int RequisitionId, RequisitionLineRequest Line) : ICreateCommand<RequisitionDetails>;

/// <summary>Removes a line from a draft requisition.</summary>
public sealed record RemoveRequisitionLine(int RequisitionId, int RequisitionLineId) : ICommand<RequisitionDetails>;

/// <summary>What a status change does to a requisition.</summary>
public enum RequisitionAction
{
    /// <summary>DRAFT to SUBMITTED: sends it for approval. It needs at least one line.</summary>
    Submit,

    /// <summary>SUBMITTED to APPROVED, with the caller as approver (PUR-3).</summary>
    Approve,

    /// <summary>SUBMITTED to REJECTED.</summary>
    Reject,

    /// <summary>DRAFT or SUBMITTED to CANCELLED.</summary>
    Cancel,
}

/// <summary>Moves a requisition through its approval.</summary>
public sealed record ChangeRequisitionStatus(int RequisitionId, RequisitionAction Action) : ICommand<RequisitionDetails>;
