using Erp.Inventory.Resources;
using Erp.Shared.Errors;
using Microsoft.AspNetCore.Http;

namespace Erp.Inventory.Errors;

/// <summary>Errors of the Inventory module. Their texts are in Resources/Messages.resx and Messages.tr.resx, keyed by code.</summary>
public static class InventoryErrors
{
    private static ErpError Error(string code, int status) => new(code, status, typeof(Messages));

    public static readonly ErpError InsufficientStock = Error("insufficient_stock", StatusCodes.Status409Conflict);
    public static readonly ErpError QuantityMustBePositive = Error("quantity_must_be_positive", StatusCodes.Status400BadRequest);
    public static readonly ErpError ReasonRequired = Error("reason_required", StatusCodes.Status400BadRequest);
    public static readonly ErpError MovementAlreadyReversed = Error("movement_already_reversed", StatusCodes.Status409Conflict);
    public static readonly ErpError TransferSameLocation = Error("transfer_same_location", StatusCodes.Status400BadRequest);
    public static readonly ErpError LocationCodeTaken = Error("location_code_taken", StatusCodes.Status409Conflict);
    public static readonly ErpError InvalidLocationType = Error("invalid_location_type", StatusCodes.Status400BadRequest);
    public static readonly ErpError UnknownItem = Error("unknown_item", StatusCodes.Status400BadRequest);
    public static readonly ErpError UnknownLocation = Error("unknown_location", StatusCodes.Status400BadRequest);
    public static readonly ErpError StockNegativeOnDate = Error("stock_negative_on_date", StatusCodes.Status409Conflict);
    public static readonly ErpError LocationInactive = Error("location_inactive", StatusCodes.Status409Conflict);
    public static readonly ErpError LocationHasStock = Error("location_has_stock", StatusCodes.Status409Conflict);
    public static readonly ErpError LocationNotFound = Error("location_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError MovementNotFound = Error("movement_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError ReversalCannotBeReversed = Error("reversal_cannot_be_reversed", StatusCodes.Status409Conflict);
    public static readonly ErpError NotAnAdjustment = Error("not_an_adjustment", StatusCodes.Status409Conflict);

    /// <summary>CORE-11: stock counts and their adjustments leave serial-numbered items alone. Argument: item code.</summary>
    public static readonly ErpError ItemHasSerialNumbers = Error("item_has_serial_numbers", StatusCodes.Status409Conflict);

    public static readonly ErpError TransferNotFound = Error("transfer_not_found", StatusCodes.Status404NotFound);

    /// <summary>The error each inventory constraint turns into (backend-rules.md rule 6).</summary>
    public static readonly ConstraintErrors Constraints = new(
        new Dictionary<string, ErpError>
        {
            ["inventory.stock_not_negative"] = InsufficientStock,
            ["inventory.stock_movement_quantity_check"] = QuantityMustBePositive,
            ["inventory.correction_has_reason"] = ReasonRequired,
            ["inventory.stock_movement_reverses_movement_id_key"] = MovementAlreadyReversed,
            ["inventory.transfer_changes_location"] = TransferSameLocation,
            ["inventory.stock_location_location_code_key"] = LocationCodeTaken,
            ["inventory.stock_location_location_type_check"] = InvalidLocationType,
            ["inventory.stock_movement_item_id_fkey"] = UnknownItem,
            ["inventory.stock_movement_location_id_fkey"] = UnknownLocation,
        },
        Unmapped:
        [
            // A request can't break these: only the backend or the database sets the values.
            "inventory.movement_type_direction_check", // movement types are reference data, changed only by SQL scripts
            "inventory.movement_type_movement_type_direction_key", // only a target for direction_matches_type
            "inventory.movement_type_has_direction", // IStockPosting sets the direction from the movement type
            "inventory.reversal_has_original", // IStockPosting builds reversals from the original movement
            "inventory.stock_movement_movement_id_location_id_item_id_quantity_dir_key", // only a target for reversal_matches_original; movement_id is unique anyway
            "inventory.stock_movement_movement_id_movement_type_location_id_item_i_key", // only a target for transfer_matches_in/out; movement_id is unique anyway
            "inventory.transfer_with_item", // only a target for item_unit_transfer's foreign key; the id is unique anyway
            "inventory.stock_transfer_in_type_check", // always the column default, TRANSFER_IN
            "inventory.stock_transfer_out_type_check", // always the column default, TRANSFER_OUT
            "inventory.stock_transfer_in_movement_id_key", // IStockPosting posts a new movement for each transfer
            "inventory.stock_transfer_out_movement_id_key", // IStockPosting posts a new movement for each transfer
        ]);
}
