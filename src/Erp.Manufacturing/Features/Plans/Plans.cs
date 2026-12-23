using System.ComponentModel.DataAnnotations;
using Erp.Shared.Commands;

namespace Erp.Manufacturing.Features.Plans;

/// <summary>A production plan: what to make in a period, for customer orders or for stock.</summary>
/// <param name="PlanId">The plan's id.</param>
/// <param name="PlanNo">Its number, such as PP-2026-0001.</param>
/// <param name="PlanName">Its name.</param>
/// <param name="PeriodStart">The first day of the period it covers.</param>
/// <param name="PeriodEnd">The last day of that period.</param>
/// <param name="Status">DRAFT, APPROVED or CLOSED. Only drafts change; production starts only from approved plans.</param>
/// <param name="StatusLabel">The status, in the caller's language.</param>
/// <param name="CreatedBy">The employee who made it.</param>
/// <param name="ApprovedBy">The employee who approved it.</param>
/// <param name="Lines">What it makes, by line number.</param>
public sealed record PlanDetails(
    int PlanId, string PlanNo, string PlanName, DateOnly PeriodStart, DateOnly PeriodEnd, string Status, string StatusLabel,
    int CreatedBy, int? ApprovedBy, IReadOnlyList<PlanLineDetails> Lines);

/// <summary>One thing a plan makes.</summary>
/// <param name="PlanLineId">The line's id.</param>
/// <param name="LineNo">Its number in the plan.</param>
/// <param name="ItemId">The item made: active and manufacturable (MFG-1).</param>
/// <param name="ItemCode">Its code.</param>
/// <param name="ItemName">Its name.</param>
/// <param name="UnitCode">The unit the quantities are in.</param>
/// <param name="UnitLabel">That unit, in the caller's language.</param>
/// <param name="SalesOrderLineId">The customer order line it's made for; empty when it's for stock.</param>
/// <param name="SalesOrderNo">That order's number.</param>
/// <param name="PlannedQuantity">How much to make.</param>
/// <param name="AssignedQuantity">How much of it production orders have taken: a completed order counts at what it received, a cancelled one not at all (MFG-10).</param>
/// <param name="PlannedStartDate">When production starts.</param>
/// <param name="PlannedFinishDate">When it's done.</param>
public sealed record PlanLineDetails(
    int PlanLineId, int LineNo, int ItemId, string ItemCode, string ItemName, string UnitCode, string UnitLabel,
    int? SalesOrderLineId, string? SalesOrderNo, decimal PlannedQuantity, decimal AssignedQuantity,
    DateOnly PlannedStartDate, DateOnly PlannedFinishDate);

/// <summary>A plan in a list.</summary>
/// <param name="PlanId">The plan's id.</param>
/// <param name="PlanNo">Its number.</param>
/// <param name="PlanName">Its name.</param>
/// <param name="PeriodStart">The first day of its period.</param>
/// <param name="PeriodEnd">The last day of its period.</param>
/// <param name="Status">DRAFT, APPROVED or CLOSED.</param>
/// <param name="StatusLabel">The status, in the caller's language.</param>
/// <param name="LineCount">How many lines it has.</param>
public sealed record PlanSummary(
    int PlanId, string PlanNo, string PlanName, DateOnly PeriodStart, DateOnly PeriodEnd, string Status, string StatusLabel, int LineCount);

/// <summary>A customer order line a plan line can make goods for.</summary>
/// <param name="SalesOrderLineId">The order line's id: a plan line's salesOrderLineId.</param>
/// <param name="SalesOrderId">Its order's id.</param>
/// <param name="SalesOrderNo">Its order's number.</param>
/// <param name="OrderedOn">When it was ordered: a plan line for it starts on that day or later (MFG-7).</param>
/// <param name="LineNo">Its number in the order.</param>
/// <param name="ItemId">The item ordered: the plan line makes the same one (MFG-6).</param>
/// <param name="ItemCode">Its code.</param>
/// <param name="ItemName">Its name.</param>
/// <param name="UnitCode">The unit the quantities are in.</param>
/// <param name="UnitLabel">That unit, in the caller's language.</param>
/// <param name="Quantity">How much was ordered.</param>
/// <param name="PlannedQuantity">How much plan lines already make for it (MFG-8).</param>
/// <param name="LeftToPlan">What plan lines can still take on: no more than is ordered but not planned, or than is left to ship once plans have made what they still have to (MFG-8).</param>
public sealed record OrderLineToPlan(
    int SalesOrderLineId, int SalesOrderId, string SalesOrderNo, DateOnly OrderedOn, int LineNo, int ItemId, string ItemCode, string ItemName,
    string UnitCode, string UnitLabel, decimal Quantity, decimal PlannedQuantity, decimal LeftToPlan);

/// <param name="PlanName">Its name.</param>
/// <param name="PeriodStart">The first day of the period it covers.</param>
/// <param name="PeriodEnd">The last day. Every line must start and finish inside the period (MFG-5).</param>
public sealed record PlanRequest(
    [Required, StringLength(150)] string? PlanName,
    [Required] DateOnly? PeriodStart,
    [Required] DateOnly? PeriodEnd);

/// <param name="ItemId">The item to make: active and manufacturable (MFG-1).</param>
/// <param name="SalesOrderLineId">
/// The customer order line it's made for: same item (MFG-6), order confirmed and dated on or before the start (MFG-7).
/// Its quantity counts toward the line's planned quantity, which can't exceed the ordered quantity (MFG-8). Leave it
/// out to make for stock.
/// </param>
/// <param name="PlannedQuantity">How much to make, in the item's unit; whole for units counted in pieces (CORE-6).</param>
/// <param name="PlannedStartDate">When production starts, within the plan period (MFG-5).</param>
/// <param name="PlannedFinishDate">When it's done, within the plan period.</param>
public sealed record PlanLineRequest(
    [Required] int? ItemId,
    int? SalesOrderLineId,
    [Range(0.001, 999_999_999)] decimal PlannedQuantity,
    [Required] DateOnly? PlannedStartDate,
    [Required] DateOnly? PlannedFinishDate);

/// <summary>Starts a draft plan with the next plan number.</summary>
public sealed record CreatePlan(PlanRequest Plan) : ICreateCommand<PlanDetails>;

/// <summary>Renames a draft or changes its period. Every line must stay inside the period (MFG-5).</summary>
public sealed record UpdatePlan(int PlanId, PlanRequest Plan) : ICommand<PlanDetails>;

/// <summary>Deletes a draft and its lines, giving back their customer orders' planned quantities.</summary>
public sealed record DeletePlan(int PlanId) : ICommand<Done>;

/// <summary>Adds a line to a draft.</summary>
public sealed record AddPlanLine(int PlanId, PlanLineRequest Line) : ICreateCommand<PlanDetails>;

/// <summary>Changes a draft's line.</summary>
public sealed record ChangePlanLine(int PlanId, int PlanLineId, PlanLineRequest Line) : ICommand<PlanDetails>;

/// <summary>Removes a line from a draft, giving back its customer order's planned quantity.</summary>
public sealed record RemovePlanLine(int PlanId, int PlanLineId) : ICommand<PlanDetails>;
