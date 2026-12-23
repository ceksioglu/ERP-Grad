using System.ComponentModel.DataAnnotations;
using Erp.Shared.Commands;

namespace Erp.Manufacturing.Features.Orders;

/// <summary>A production order: making part of an approved plan line, with its own BOM, routing, components and operations.</summary>
/// <param name="ProductionOrderId">The order's id.</param>
/// <param name="OrderNo">Its number, such as UE-2027-0001.</param>
/// <param name="PlanId">The production plan it comes from.</param>
/// <param name="PlanNo">That plan's number.</param>
/// <param name="PlanStatus">That plan's status: DRAFT, APPROVED or CLOSED. Once it's CLOSED, the order takes no more receipts (MFG-16).</param>
/// <param name="PlanStatusLabel">That status, in the caller's language.</param>
/// <param name="PlanLineId">The plan line it makes part of.</param>
/// <param name="ItemId">The item it makes.</param>
/// <param name="ItemCode">That item's code.</param>
/// <param name="ItemName">That item's name.</param>
/// <param name="UnitCode">The unit the quantities are in.</param>
/// <param name="UnitLabel">That unit, in the caller's language.</param>
/// <param name="BomId">The BOM it uses: approved and in effect on its planned start (MFG-9).</param>
/// <param name="BomRevision">That BOM's revision.</param>
/// <param name="RoutingId">The routing it uses: the item's approved one (MFG-9).</param>
/// <param name="RoutingRevision">That routing's revision.</param>
/// <param name="PlannedQuantity">How much to make.</param>
/// <param name="ReceivedQuantity">How much has been received into stock so far.</param>
/// <param name="Status">PLANNED, RELEASED, IN_PROGRESS, COMPLETED or CANCELLED, in that order (MFG-13).</param>
/// <param name="StatusLabel">The status, in the caller's language.</param>
/// <param name="PlannedStartDate">When it's planned to start.</param>
/// <param name="PlannedFinishDate">When it's planned to finish.</param>
/// <param name="ActualStartDate">When it started.</param>
/// <param name="ActualFinishDate">When it was completed.</param>
/// <param name="ResponsibleEmployeeId">The employee responsible for it; handed over before they leave (HR-7).</param>
/// <param name="Components">The materials it needs, from its BOM (MFG-11).</param>
/// <param name="Operations">Its steps, from its routing (MFG-11).</param>
public sealed record ProductionOrderDetails(
    int ProductionOrderId, string OrderNo, int PlanId, string PlanNo, string PlanStatus, string PlanStatusLabel, int PlanLineId, int ItemId,
    string ItemCode, string ItemName, string UnitCode, string UnitLabel, int BomId, string BomRevision, int RoutingId, string RoutingRevision,
    decimal PlannedQuantity, decimal ReceivedQuantity, string Status, string StatusLabel,
    DateOnly PlannedStartDate, DateOnly PlannedFinishDate, DateOnly? ActualStartDate, DateOnly? ActualFinishDate, int ResponsibleEmployeeId,
    IReadOnlyList<OrderComponentDetails> Components, IReadOnlyList<OrderOperationDetails> Operations);

/// <summary>A material a production order needs.</summary>
/// <param name="ComponentItemId">The material.</param>
/// <param name="ItemCode">Its code.</param>
/// <param name="ItemName">Its name.</param>
/// <param name="UnitCode">The unit the quantities are in.</param>
/// <param name="UnitLabel">That unit, in the caller's language.</param>
/// <param name="RequiredQuantity">How much the order needs: from the BOM, scrap included, rounded up together with the plan line's other orders (MFG-15).</param>
/// <param name="IssuedQuantity">How much has been issued to it so far, less returns.</param>
/// <param name="SplitExtraQuantity">
/// How much more of it the plan line's orders require together than one order for the same quantity would: an order never
/// requires less than one unit, or 0.001 where the unit has fractions, so small ones add up. It isn't a shortage yet: a later
/// order for the line can take less and make up for it. 0 for a cancelled order (MFG-15).
/// </param>
public sealed record OrderComponentDetails(
    int ComponentItemId, string ItemCode, string ItemName, string UnitCode, string UnitLabel, decimal RequiredQuantity, decimal IssuedQuantity,
    decimal SplitExtraQuantity);

/// <summary>A step of a production order.</summary>
/// <param name="OrderOperationId">The step's id on this order.</param>
/// <param name="OperationNo">Its number: steps run in this order.</param>
/// <param name="OperationName">What's done.</param>
/// <param name="WorkCenterCode">Where it's done.</param>
/// <param name="PlannedSetupMinutes">Minutes to set up.</param>
/// <param name="PlannedRunMinutes">Minutes to make the whole planned quantity.</param>
/// <param name="Status">WAITING, IN_PROGRESS or COMPLETED.</param>
/// <param name="StatusLabel">The status, in the caller's language.</param>
/// <param name="OperatorId">The employee who started it.</param>
public sealed record OrderOperationDetails(
    int OrderOperationId, int OperationNo, string OperationName, string WorkCenterCode, decimal PlannedSetupMinutes, decimal PlannedRunMinutes,
    string Status, string StatusLabel, int? OperatorId);

/// <summary>A production order in a list.</summary>
/// <param name="ProductionOrderId">The order's id.</param>
/// <param name="OrderNo">Its number.</param>
/// <param name="ItemId">The item it makes.</param>
/// <param name="ItemCode">That item's code.</param>
/// <param name="ItemName">That item's name.</param>
/// <param name="PlannedQuantity">How much to make.</param>
/// <param name="ReceivedQuantity">How much has been received so far.</param>
/// <param name="Status">PLANNED, RELEASED, IN_PROGRESS, COMPLETED or CANCELLED.</param>
/// <param name="StatusLabel">The status, in the caller's language.</param>
/// <param name="PlannedStartDate">When it's planned to start.</param>
/// <param name="PlannedFinishDate">When it's planned to finish.</param>
/// <param name="ResponsibleEmployeeId">The employee responsible for it.</param>
public sealed record ProductionOrderSummary(
    int ProductionOrderId, string OrderNo, int ItemId, string ItemCode, string ItemName, decimal PlannedQuantity, decimal ReceivedQuantity,
    string Status, string StatusLabel, DateOnly PlannedStartDate, DateOnly PlannedFinishDate, int ResponsibleEmployeeId);

/// <param name="ProductionPlanLineId">The line of an approved plan to make part of (MFG-12).</param>
/// <param name="PlannedQuantity">How much to make: no more than what's left of the line (MFG-10); whole for items counted in pieces (CORE-6).</param>
/// <param name="PlannedStartDate">
/// When it's planned to start. The plan line's start if left out. Inside the plan's period, on a day the BOM the plan
/// line was planned with is in effect (MFG-12).
/// </param>
/// <param name="PlannedFinishDate">When it's planned to finish, inside the plan's period. The plan line's finish if left out.</param>
/// <param name="ResponsibleEmployeeId">The active employee responsible for it. The signed-in employee if left out.</param>
public sealed record NewOrderRequest(
    [Required] int? ProductionPlanLineId,
    [Range(0.001, 999_999_999)] decimal PlannedQuantity,
    DateOnly? PlannedStartDate,
    DateOnly? PlannedFinishDate,
    int? ResponsibleEmployeeId);

/// <param name="Date">The day it happened: not in the future (CORE-7). Today if left out.</param>
public sealed record OrderDateRequest(DateOnly? Date);

/// <param name="EmployeeId">The active employee who takes the order over.</param>
public sealed record ResponsibleRequest([Required] int? EmployeeId);

/// <summary>Creates a production order for part of an approved plan line (MFG-9 to MFG-12).</summary>
public sealed record CreateOrder(NewOrderRequest Order) : ICreateCommand<ProductionOrderDetails>;

/// <summary>PLANNED to RELEASED: the order may be worked on.</summary>
public sealed record ReleaseOrder(int ProductionOrderId) : ICommand<ProductionOrderDetails>;

/// <summary>RELEASED to IN_PROGRESS, on the day it started (MFG-13).</summary>
public sealed record StartOrder(int ProductionOrderId, DateOnly? StartedOn) : ICommand<ProductionOrderDetails>;

/// <summary>IN_PROGRESS to COMPLETED, on the day it finished, once something has been received, and not before the last receipt (MFG-13).</summary>
public sealed record CompleteOrder(int ProductionOrderId, DateOnly? FinishedOn) : ICommand<ProductionOrderDetails>;

/// <summary>Hands an unfinished order to another active employee (HR-7).</summary>
public sealed record HandOverOrder(int ProductionOrderId, int EmployeeId) : ICommand<ProductionOrderDetails>;

/// <summary>WAITING to IN_PROGRESS: the signed-in employee starts an operation of an order in progress.</summary>
public sealed record StartOperation(int ProductionOrderId, int OrderOperationId) : ICommand<ProductionOrderDetails>;

/// <summary>IN_PROGRESS to COMPLETED: an operation is done.</summary>
public sealed record CompleteOperation(int ProductionOrderId, int OrderOperationId) : ICommand<ProductionOrderDetails>;
