using System.ComponentModel.DataAnnotations;
using Erp.Shared.Commands;

namespace Erp.Manufacturing.Features.Boms;

/// <summary>One revision of an item's bill of materials: what goes into making it.</summary>
/// <param name="BomId">The BOM's id.</param>
/// <param name="ItemId">The item it makes.</param>
/// <param name="ItemCode">That item's code.</param>
/// <param name="ItemName">That item's name.</param>
/// <param name="Revision">A, B, C, …: each item's revisions in order.</param>
/// <param name="Status">DRAFT, APPROVED or OBSOLETE. Only drafts change; production uses approved ones.</param>
/// <param name="StatusLabel">The status, in the caller's language.</param>
/// <param name="BaseQuantity">How many units of the item the line quantities make.</param>
/// <param name="EffectiveFrom">The first day it's in effect.</param>
/// <param name="EffectiveTo">The last day it's in effect; empty while open-ended.</param>
/// <param name="ApprovedBy">The employee who approved it.</param>
/// <param name="Lines">Its components, by line number.</param>
public sealed record BomDetails(
    int BomId, int ItemId, string ItemCode, string ItemName, string Revision, string Status, string StatusLabel,
    decimal BaseQuantity, DateOnly EffectiveFrom, DateOnly? EffectiveTo, int? ApprovedBy, IReadOnlyList<BomLineDetails> Lines);

/// <summary>A component of a BOM.</summary>
/// <param name="BomLineId">The line's id.</param>
/// <param name="LineNo">Its number in the BOM.</param>
/// <param name="ComponentItemId">The component.</param>
/// <param name="ComponentCode">Its item code.</param>
/// <param name="ComponentName">Its name.</param>
/// <param name="UnitCode">The unit the quantity is in.</param>
/// <param name="UnitLabel">That unit, in the caller's language.</param>
/// <param name="QuantityPer">How much of it goes into the BOM's base quantity.</param>
/// <param name="ScrapPercent">How much more is lost in production, in percent.</param>
public sealed record BomLineDetails(
    int BomLineId, int LineNo, int ComponentItemId, string ComponentCode, string ComponentName, string UnitCode, string UnitLabel,
    decimal QuantityPer, decimal ScrapPercent);

/// <summary>A BOM in a list.</summary>
/// <param name="BomId">The BOM's id.</param>
/// <param name="ItemId">The item it makes.</param>
/// <param name="ItemCode">That item's code.</param>
/// <param name="ItemName">That item's name.</param>
/// <param name="Revision">A, B, C, …</param>
/// <param name="Status">DRAFT, APPROVED or OBSOLETE.</param>
/// <param name="StatusLabel">The status, in the caller's language.</param>
/// <param name="BaseQuantity">How many units of the item the line quantities make.</param>
/// <param name="EffectiveFrom">The first day it's in effect.</param>
/// <param name="EffectiveTo">The last day it's in effect; empty while open-ended.</param>
/// <param name="LineCount">How many components it has.</param>
public sealed record BomSummary(
    int BomId, int ItemId, string ItemCode, string ItemName, string Revision, string Status, string StatusLabel,
    decimal BaseQuantity, DateOnly EffectiveFrom, DateOnly? EffectiveTo, int LineCount);

/// <param name="ItemId">The item the BOM makes: active and manufacturable (MFG-1).</param>
/// <param name="BaseQuantity">How many units of the item the line quantities make. 1 if left out.</param>
/// <param name="EffectiveFrom">The first day it's in effect. Today if left out.</param>
/// <param name="EffectiveTo">The last day it's in effect. Leave it out for an open-ended BOM.</param>
public sealed record NewBomRequest(
    [Required] int? ItemId,
    [Range(0.001, 999_999_999)] decimal? BaseQuantity,
    DateOnly? EffectiveFrom,
    DateOnly? EffectiveTo);

/// <param name="BaseQuantity">How many units of the item the line quantities make.</param>
/// <param name="EffectiveFrom">The first day it's in effect.</param>
/// <param name="EffectiveTo">The last day it's in effect. Leave it out for an open-ended BOM.</param>
public sealed record BomRequest(
    [Range(0.001, 999_999_999)] decimal BaseQuantity,
    [Required] DateOnly? EffectiveFrom,
    DateOnly? EffectiveTo);

/// <param name="EffectiveFrom">The first day the new revision is in effect. Today if left out.</param>
/// <param name="EffectiveTo">The last day it's in effect. Leave it out for an open-ended revision.</param>
public sealed record RevisionRequest(DateOnly? EffectiveFrom, DateOnly? EffectiveTo);

/// <param name="ComponentItemId">The component: an active, consumable item (MFG-1), once per BOM.</param>
/// <param name="QuantityPer">How much of it goes into the BOM's base quantity, in the component's unit.</param>
/// <param name="ScrapPercent">How much more is lost in production, in percent: at least 0, less than 100. 0 if left out.</param>
public sealed record BomLineRequest(
    [Required] int? ComponentItemId,
    [Range(0.0001, 9_999_999_999)] decimal QuantityPer,
    [Range(0d, 99.99d)] decimal ScrapPercent);

/// <summary>Starts a new draft BOM for an item, as its next revision.</summary>
public sealed record CreateBom(int ItemId, decimal BaseQuantity, DateOnly? EffectiveFrom, DateOnly? EffectiveTo) : ICreateCommand<BomDetails>;

/// <summary>Copies a BOM's lines into a new draft: the item's next revision (MFG-4).</summary>
public sealed record CopyBom(int BomId, DateOnly? EffectiveFrom, DateOnly? EffectiveTo) : ICreateCommand<BomDetails>;

/// <summary>Changes a draft's base quantity and dates.</summary>
public sealed record UpdateBom(int BomId, decimal BaseQuantity, DateOnly EffectiveFrom, DateOnly? EffectiveTo) : ICommand<BomDetails>;

/// <summary>Deletes a draft and its lines.</summary>
public sealed record DeleteBom(int BomId) : ICommand<Done>;

/// <summary>Adds a component to a draft.</summary>
public sealed record AddBomLine(int BomId, int ComponentItemId, decimal QuantityPer, decimal ScrapPercent) : ICreateCommand<BomDetails>;

/// <summary>Changes a draft's line: its component, quantity or scrap.</summary>
public sealed record ChangeBomLine(int BomId, int BomLineId, int ComponentItemId, decimal QuantityPer, decimal ScrapPercent) : ICommand<BomDetails>;

/// <summary>Removes a line from a draft.</summary>
public sealed record RemoveBomLine(int BomId, int BomLineId) : ICommand<BomDetails>;

/// <summary>Approves a draft. An earlier approved revision of the item ends the day before it starts (MFG-3).</summary>
public sealed record ApproveBom(int BomId) : ICommand<BomDetails>;

/// <summary>Takes an approved BOM out of use.</summary>
public sealed record ObsoleteBom(int BomId) : ICommand<BomDetails>;
