using System.ComponentModel.DataAnnotations;
using Erp.Shared.Commands;

namespace Erp.Manufacturing.Features.Routings;

/// <summary>One revision of an item's routing: the steps that make it, in order.</summary>
/// <param name="RoutingId">The routing's id.</param>
/// <param name="ItemId">The item it makes.</param>
/// <param name="ItemCode">That item's code.</param>
/// <param name="ItemName">That item's name.</param>
/// <param name="Revision">A, B, C, …: each item's revisions in order.</param>
/// <param name="Status">DRAFT, APPROVED or OBSOLETE. Only drafts change; an item has at most one approved routing.</param>
/// <param name="StatusLabel">The status, in the caller's language.</param>
/// <param name="Operations">Its steps, by operation number.</param>
public sealed record RoutingDetails(
    int RoutingId, int ItemId, string ItemCode, string ItemName, string Revision, string Status, string StatusLabel,
    IReadOnlyList<OperationDetails> Operations);

/// <summary>A step of a routing.</summary>
/// <param name="RoutingOperationId">The operation's id.</param>
/// <param name="OperationNo">Its number: steps run in this order.</param>
/// <param name="OperationName">What's done.</param>
/// <param name="WorkCenterId">Where it's done.</param>
/// <param name="WorkCenterCode">That work centre's code.</param>
/// <param name="WorkCenterName">That work centre's name.</param>
/// <param name="SetupMinutes">Minutes to set up, once per production order.</param>
/// <param name="RunMinutesPerUnit">Minutes for each unit made.</param>
public sealed record OperationDetails(
    int RoutingOperationId, int OperationNo, string OperationName, int WorkCenterId, string WorkCenterCode, string WorkCenterName,
    decimal SetupMinutes, decimal RunMinutesPerUnit);

/// <summary>A routing in a list.</summary>
/// <param name="RoutingId">The routing's id.</param>
/// <param name="ItemId">The item it makes.</param>
/// <param name="ItemCode">That item's code.</param>
/// <param name="ItemName">That item's name.</param>
/// <param name="Revision">A, B, C, …</param>
/// <param name="Status">DRAFT, APPROVED or OBSOLETE.</param>
/// <param name="StatusLabel">The status, in the caller's language.</param>
/// <param name="OperationCount">How many steps it has.</param>
public sealed record RoutingSummary(
    int RoutingId, int ItemId, string ItemCode, string ItemName, string Revision, string Status, string StatusLabel, int OperationCount);

/// <param name="ItemId">The item the routing makes: active and manufacturable (MFG-1).</param>
public sealed record NewRoutingRequest([Required] int? ItemId);

/// <param name="OperationNo">Its number: steps run in this order. Leave it out for the next ten (10, 20, 30, …).</param>
/// <param name="OperationName">What's done.</param>
/// <param name="WorkCenterId">Where it's done: an active work centre.</param>
/// <param name="SetupMinutes">Minutes to set up, once per production order. 0 if left out.</param>
/// <param name="RunMinutesPerUnit">Minutes for each unit made.</param>
public sealed record OperationRequest(
    [Range(1, 99_999)] int? OperationNo,
    [Required, StringLength(100)] string? OperationName,
    [Required] int? WorkCenterId,
    [Range(0d, 999_999d)] decimal SetupMinutes,
    [Required, Range(0d, 999_999d)] decimal? RunMinutesPerUnit);

/// <summary>Starts a new draft routing for an item, as its next revision.</summary>
public sealed record CreateRouting(int ItemId) : ICreateCommand<RoutingDetails>;

/// <summary>Copies a routing's operations into a new draft: the item's next revision.</summary>
public sealed record CopyRouting(int RoutingId) : ICreateCommand<RoutingDetails>;

/// <summary>Deletes a draft and its operations.</summary>
public sealed record DeleteRouting(int RoutingId) : ICommand<Done>;

/// <summary>Adds a step to a draft.</summary>
public sealed record AddOperation(int RoutingId, OperationRequest Operation) : ICreateCommand<RoutingDetails>;

/// <summary>Changes a draft's step. Without an operation number, it keeps its own.</summary>
public sealed record ChangeOperation(int RoutingId, int RoutingOperationId, OperationRequest Operation) : ICommand<RoutingDetails>;

/// <summary>Removes a step from a draft.</summary>
public sealed record RemoveOperation(int RoutingId, int RoutingOperationId) : ICommand<RoutingDetails>;

/// <summary>Approves a draft. The item's earlier approved routing becomes obsolete.</summary>
public sealed record ApproveRouting(int RoutingId) : ICommand<RoutingDetails>;

/// <summary>Takes an approved routing out of use.</summary>
public sealed record ObsoleteRouting(int RoutingId) : ICommand<RoutingDetails>;
