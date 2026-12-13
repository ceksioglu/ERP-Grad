using Erp.Manufacturing.Resources;
using Erp.Shared.Errors;
using Microsoft.AspNetCore.Http;

namespace Erp.Manufacturing.Errors;

/// <summary>Errors of the Manufacturing module. Their texts are in Resources/Messages.resx and Messages.tr.resx, keyed by code.</summary>
public static class ManufacturingErrors
{
    private static ErpError Error(string code, int status) => new(code, status, typeof(Messages));

    // Items (MFG-1)
    public static readonly ErpError UnknownItem = Error("unknown_item", StatusCodes.Status400BadRequest);
    public static readonly ErpError ItemInactive = Error("item_inactive", StatusCodes.Status409Conflict);
    public static readonly ErpError ItemNotManufacturable = Error("item_not_manufacturable", StatusCodes.Status409Conflict);
    public static readonly ErpError ComponentNotConsumable = Error("component_not_consumable", StatusCodes.Status409Conflict);

    /// <summary>A BOM or plan dated before 2000. Arguments: the date, the earliest one.</summary>
    public static readonly ErpError DateTooEarly = Error("date_too_early", StatusCodes.Status400BadRequest);

    // Bills of materials (MFG-2 to MFG-4)
    public static readonly ErpError BomNotFound = Error("bom_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError BomLineNotFound = Error("bom_line_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError BomCycle = Error("bom_cycle", StatusCodes.Status409Conflict);
    public static readonly ErpError BomNotDraft = Error("bom_not_draft", StatusCodes.Status409Conflict);
    public static readonly ErpError BomNotApproved = Error("bom_not_approved", StatusCodes.Status409Conflict);
    public static readonly ErpError BomHasNoLines = Error("bom_has_no_lines", StatusCodes.Status409Conflict);
    public static readonly ErpError BomOverlap = Error("bom_overlap", StatusCodes.Status409Conflict);
    public static readonly ErpError BomInUse = Error("bom_in_use", StatusCodes.Status409Conflict);
    public static readonly ErpError BomComponentDuplicate = Error("bom_component_duplicate", StatusCodes.Status409Conflict);
    public static readonly ErpError InvalidBomDates = Error("invalid_bom_dates", StatusCodes.Status400BadRequest);
    public static readonly ErpError QuantityMustBePositive = Error("quantity_must_be_positive", StatusCodes.Status400BadRequest);
    public static readonly ErpError InvalidScrapPercent = Error("invalid_scrap_percent", StatusCodes.Status400BadRequest);

    /// <summary>The error each constraint turns into (backend-rules.md rule 6).</summary>
    public static readonly ConstraintErrors Constraints = new(
        new Dictionary<string, ErpError>
        {
            ["engineering.approved_bom_no_overlap"] = BomOverlap, // MFG-3
            ["engineering.bom_dates"] = InvalidBomDates,
            ["engineering.bom_base_quantity_check"] = QuantityMustBePositive,
            ["engineering.bom_line_quantity_per_check"] = QuantityMustBePositive,
            ["engineering.bom_line_scrap_percent_check"] = InvalidScrapPercent,
            ["engineering.bom_line_bom_id_component_item_id_key"] = BomComponentDuplicate,
        },
        Unmapped:
        [
            // A request can't break these: only the backend sets the values.
            "engineering.approved_bom_has_approver", // approval always records the signed-in employee
            "engineering.bom_status_check", // statuses change only through draft, approve and retire
            "engineering.bom_item_id_revision_key", // revisions are numbered under a lock on the item's BOMs
            "engineering.bom_bom_id_item_id_key", // only a target for production orders' order_matches_bom; bom_id is unique anyway
            "engineering.bom_line_line_no_check", // line numbers are given out from 1
            "engineering.bom_line_bom_id_line_no_key", // line numbers are given out while the BOM is locked
        ]);
}
