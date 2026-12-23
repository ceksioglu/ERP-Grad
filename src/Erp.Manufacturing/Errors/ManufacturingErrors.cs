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

    /// <summary>INV-9: material issues don't name units, so a serial-numbered item can't be a material. Argument: item code.</summary>
    public static readonly ErpError ComponentHasSerialNumbers = Error("component_has_serial_numbers", StatusCodes.Status409Conflict);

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
    public static readonly ErpError BomNeededByPlan = Error("bom_needed_by_plan", StatusCodes.Status409Conflict);
    public static readonly ErpError BomComponentDuplicate = Error("bom_component_duplicate", StatusCodes.Status409Conflict);
    public static readonly ErpError InvalidBomDates = Error("invalid_bom_dates", StatusCodes.Status400BadRequest);
    public static readonly ErpError QuantityMustBePositive = Error("quantity_must_be_positive", StatusCodes.Status400BadRequest);
    public static readonly ErpError InvalidScrapPercent = Error("invalid_scrap_percent", StatusCodes.Status400BadRequest);

    // Work centres
    public static readonly ErpError WorkCenterNotFound = Error("work_center_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError UnknownWorkCenter = Error("unknown_work_center", StatusCodes.Status400BadRequest);
    public static readonly ErpError WorkCenterCodeTaken = Error("work_center_code_taken", StatusCodes.Status409Conflict);
    public static readonly ErpError WorkCenterInactive = Error("work_center_inactive", StatusCodes.Status409Conflict);
    public static readonly ErpError WorkCenterInUse = Error("work_center_in_use", StatusCodes.Status409Conflict);
    public static readonly ErpError UnknownDepartment = Error("unknown_department", StatusCodes.Status400BadRequest);
    public static readonly ErpError DepartmentInactive = Error("department_inactive", StatusCodes.Status409Conflict);
    public static readonly ErpError InvalidCapacity = Error("invalid_capacity", StatusCodes.Status400BadRequest);
    public static readonly ErpError InvalidHourlyRate = Error("invalid_hourly_rate", StatusCodes.Status400BadRequest);

    // Routings
    public static readonly ErpError RoutingNotFound = Error("routing_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError OperationNotFound = Error("operation_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError RoutingNotDraft = Error("routing_not_draft", StatusCodes.Status409Conflict);
    public static readonly ErpError RoutingNotApproved = Error("routing_not_approved", StatusCodes.Status409Conflict);
    public static readonly ErpError RoutingHasNoOperations = Error("routing_has_no_operations", StatusCodes.Status409Conflict);
    public static readonly ErpError OperationNoTaken = Error("operation_no_taken", StatusCodes.Status409Conflict);
    public static readonly ErpError InvalidOperationNo = Error("invalid_operation_no", StatusCodes.Status400BadRequest);
    public static readonly ErpError InvalidMinutes = Error("invalid_minutes", StatusCodes.Status400BadRequest);

    // Production plans (MFG-5 to MFG-8)
    public static readonly ErpError PlanNotFound = Error("plan_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError PlanLineNotFound = Error("plan_line_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError PlanNotDraft = Error("plan_not_draft", StatusCodes.Status409Conflict);
    public static readonly ErpError InvalidPlanPeriod = Error("invalid_plan_period", StatusCodes.Status400BadRequest);
    public static readonly ErpError InvalidPlanLineDates = Error("invalid_plan_line_dates", StatusCodes.Status400BadRequest);
    public static readonly ErpError PlanLineOutsidePeriod = Error("plan_line_outside_period", StatusCodes.Status409Conflict);
    public static readonly ErpError UnknownSalesOrderLine = Error("unknown_sales_order_line", StatusCodes.Status400BadRequest);
    public static readonly ErpError PlanLineItemMismatch = Error("plan_line_item_mismatch", StatusCodes.Status409Conflict);
    public static readonly ErpError SalesOrderNotConfirmed = Error("sales_order_not_confirmed", StatusCodes.Status409Conflict);
    public static readonly ErpError PlanLineBeforeOrder = Error("plan_line_before_order", StatusCodes.Status409Conflict);
    public static readonly ErpError PlannedBeyondLeftToShip = Error("planned_beyond_left_to_ship", StatusCodes.Status409Conflict);

    // Plan approval and closing (MFG-5, MFG-23)
    public static readonly ErpError PlanHasNoLines = Error("plan_has_no_lines", StatusCodes.Status409Conflict);
    public static readonly ErpError NoBomInEffect = Error("no_bom_in_effect", StatusCodes.Status409Conflict);
    public static readonly ErpError NoApprovedRouting = Error("no_approved_routing", StatusCodes.Status409Conflict);
    public static readonly ErpError SubAssemblyBeforePeriod = Error("sub_assembly_before_period", StatusCodes.Status409Conflict);
    public static readonly ErpError ShortageCannotBeSupplied = Error("shortage_cannot_be_supplied", StatusCodes.Status409Conflict);
    public static readonly ErpError PlanNotApproved = Error("plan_not_approved", StatusCodes.Status409Conflict);
    public static readonly ErpError PlanHasOpenOrders = Error("plan_has_open_orders", StatusCodes.Status409Conflict);

    // Production orders (MFG-9 to MFG-13)
    public static readonly ErpError ProductionOrderNotFound = Error("production_order_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError UnknownPlanLine = Error("unknown_plan_line", StatusCodes.Status400BadRequest);
    public static readonly ErpError OrderExceedsPlanLine = Error("order_exceeds_plan_line", StatusCodes.Status409Conflict);

    /// <summary>A production order dated outside its plan's period. Arguments: start, finish, plan number, period start, period end.</summary>
    public static readonly ErpError OrderOutsidePlanPeriod = Error("order_outside_plan_period", StatusCodes.Status409Conflict);

    /// <summary>
    /// A production order that would use another BOM revision than its plan line was planned with. Arguments: item code,
    /// the order's revision, the order's start, the plan line's revision, the plan line's start.
    /// </summary>
    public static readonly ErpError OrderBomDiffersFromPlan = Error("order_bom_differs_from_plan", StatusCodes.Status409Conflict);
    public static readonly ErpError InvalidOrderDates = Error("invalid_order_dates", StatusCodes.Status400BadRequest);
    public static readonly ErpError ResponsibleNotActive = Error("responsible_not_active", StatusCodes.Status409Conflict);
    public static readonly ErpError OrderNotPlanned = Error("order_not_planned", StatusCodes.Status409Conflict);
    public static readonly ErpError OrderNotReleased = Error("order_not_released", StatusCodes.Status409Conflict);
    public static readonly ErpError StartAfterMaterialIssued = Error("start_after_material_issued", StatusCodes.Status409Conflict);
    public static readonly ErpError OrderNotInProgress = Error("order_not_in_progress", StatusCodes.Status409Conflict);
    public static readonly ErpError OrderFinished = Error("order_finished", StatusCodes.Status409Conflict);
    public static readonly ErpError NothingReceived = Error("nothing_received", StatusCodes.Status409Conflict);
    public static readonly ErpError FinishBeforeStart = Error("finish_before_start", StatusCodes.Status400BadRequest);

    /// <summary>Completing an order on a day before goods were received from it. Arguments: order number, the latest receipt's day.</summary>
    public static readonly ErpError FinishBeforeReceipt = Error("finish_before_receipt", StatusCodes.Status409Conflict);
    public static readonly ErpError OrderOperationNotFound = Error("order_operation_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError OperationNotWaiting = Error("operation_not_waiting", StatusCodes.Status409Conflict);
    public static readonly ErpError OperationNotStarted = Error("operation_not_started", StatusCodes.Status409Conflict);
    public static readonly ErpError PreviousOperationNotStarted = Error("previous_operation_not_started", StatusCodes.Status409Conflict);
    public static readonly ErpError PreviousOperationNotCompleted = Error("previous_operation_not_completed", StatusCodes.Status409Conflict);

    // Material issues and returns, cancelling (MFG-14, MFG-15, MFG-21)
    public static readonly ErpError OrderNotOpenForMaterial = Error("order_not_open_for_material", StatusCodes.Status409Conflict);
    public static readonly ErpError MaterialBeforeStart = Error("material_before_start", StatusCodes.Status409Conflict);
    public static readonly ErpError ComponentNotInOrder = Error("component_not_in_order", StatusCodes.Status400BadRequest);
    public static readonly ErpError IssueExceedsRequirement = Error("issue_exceeds_requirement", StatusCodes.Status409Conflict);
    public static readonly ErpError ReturnExceedsIssued = Error("return_exceeds_issued", StatusCodes.Status409Conflict);
    public static readonly ErpError ReturnUsedByReceipts = Error("return_used_by_receipts", StatusCodes.Status409Conflict);
    public static readonly ErpError OrderHasReceipts = Error("order_has_receipts", StatusCodes.Status409Conflict);

    // Receipts and serial numbers (MFG-16 to MFG-19, SAL-16)
    public static readonly ErpError OrderNotStartedForReceipt = Error("order_not_started_for_receipt", StatusCodes.Status409Conflict);
    public static readonly ErpError ReceiptBeforeStart = Error("receipt_before_start", StatusCodes.Status409Conflict);

    /// <summary>A receipt on a completed order dated after it finished. Arguments: order number, its finish day.</summary>
    public static readonly ErpError ReceiptAfterFinish = Error("receipt_after_finish", StatusCodes.Status409Conflict);

    /// <summary>A receipt on an order whose plan is closed. Arguments: plan number, order number.</summary>
    public static readonly ErpError PlanClosed = Error("plan_closed", StatusCodes.Status409Conflict);
    public static readonly ErpError ReceiptExceedsPlanned = Error("receipt_exceeds_planned", StatusCodes.Status409Conflict);

    /// <summary>
    /// A late receipt on a completed order whose plan line has no room left: what it didn't make was ordered again (MFG-10).
    /// Arguments: order number, how much more its plan line can take.
    /// </summary>
    public static readonly ErpError ReceiptExceedsPlanLine = Error("receipt_exceeds_plan_line", StatusCodes.Status409Conflict);
    public static readonly ErpError MaterialNotIssued = Error("material_not_issued", StatusCodes.Status409Conflict);
    public static readonly ErpError SerialNumbersMismatch = Error("serial_numbers_mismatch", StatusCodes.Status400BadRequest);
    public static readonly ErpError SerialNumbersNotAllowed = Error("serial_numbers_not_allowed", StatusCodes.Status400BadRequest);
    public static readonly ErpError DuplicateSerialNumber = Error("duplicate_serial_number", StatusCodes.Status400BadRequest);
    public static readonly ErpError InvalidSerialNumber = Error("invalid_serial_number", StatusCodes.Status400BadRequest);
    public static readonly ErpError SerialNumberTaken = Error("serial_number_taken", StatusCodes.Status409Conflict);
    public static readonly ErpError ItemUnitNotInStock = Error("item_unit_not_in_stock", StatusCodes.Status409Conflict);

    // Where units are (INV-9)
    public static readonly ErpError ItemUnitNotFound = Error("item_unit_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError UnknownLocation = Error("unknown_location", StatusCodes.Status400BadRequest);
    public static readonly ErpError ItemUnitLocationUnknown = Error("item_unit_location_unknown", StatusCodes.Status409Conflict);
    public static readonly ErpError ItemUnitElsewhere = Error("item_unit_elsewhere", StatusCodes.Status409Conflict);
    public static readonly ErpError ItemUnitNotThereYet = Error("item_unit_not_there_yet", StatusCodes.Status409Conflict);
    public static readonly ErpError ItemUnitNotWithCustomer = Error("item_unit_not_with_customer", StatusCodes.Status409Conflict);
    public static readonly ErpError ItemUnitShippedLater = Error("item_unit_shipped_later", StatusCodes.Status409Conflict);
    public static readonly ErpError ItemUnitLocationKnown = Error("item_unit_location_known", StatusCodes.Status409Conflict);
    public static readonly ErpError ItemUnitOverStock = Error("item_unit_over_stock", StatusCodes.Status409Conflict);
    public static readonly ErpError SerialNumbersNotRecorded = Error("serial_numbers_not_recorded", StatusCodes.Status409Conflict);

    // Reports
    public static readonly ErpError WeekStartNotMonday = Error("week_start_not_monday", StatusCodes.Status400BadRequest);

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
            ["engineering.work_center_work_center_code_key"] = WorkCenterCodeTaken,
            ["engineering.work_center_capacity_hours_per_day_check"] = InvalidCapacity,
            ["engineering.work_center_hourly_rate_check"] = InvalidHourlyRate,
            ["engineering.routing_operation_routing_id_operation_no_key"] = OperationNoTaken,
            ["engineering.routing_operation_operation_no_check"] = InvalidOperationNo,
            ["engineering.routing_operation_setup_minutes_check"] = InvalidMinutes,
            ["engineering.routing_operation_run_minutes_per_unit_check"] = InvalidMinutes,
            ["planning.plan_period"] = InvalidPlanPeriod,
            ["planning.plan_line_dates"] = InvalidPlanLineDates,
            ["planning.production_plan_line_planned_quantity_check"] = QuantityMustBePositive,
            ["planning.plan_line_matches_sale"] = PlanLineItemMismatch, // MFG-6
            ["planning.assigned_within_planned"] = OrderExceedsPlanLine, // MFG-10
            ["production.production_order_planned_quantity_check"] = QuantityMustBePositive,
            ["production.order_planned_dates"] = InvalidOrderDates,
            ["production.order_actual_dates"] = FinishBeforeStart,
            ["production.issued_within_required"] = IssueExceedsRequirement, // MFG-15
            ["production.material_matches_order"] = ComponentNotInOrder,
            ["production.received_within_planned"] = ReceiptExceedsPlanned, // MFG-17
            ["production.item_unit_item_id_serial_number_key"] = SerialNumberTaken,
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
            "engineering.routing_status_check", // statuses change only through draft, approve and retire
            "engineering.routing_item_id_revision_key", // revisions are numbered under a lock on the item's routings
            "engineering.routing_routing_id_item_id_key", // only a target for production orders' order_matches_routing; routing_id is unique anyway
            "engineering.routing_operation_routing_operation_id_routing_id_key", // only a target for production order operations; the id is unique anyway
            "planning.production_plan_status_check", // statuses change only through draft, approve and close
            "planning.approved_plan_has_approver", // approval always records the signed-in employee
            "planning.production_plan_plan_no_key", // plan numbers are given out under a lock
            "planning.production_plan_line_line_no_check", // line numbers are given out from 1
            "planning.production_plan_line_production_plan_id_line_no_key", // line numbers are given out while the plan is locked
            "planning.production_plan_line_production_plan_line_id_item_id_key", // only a target for production orders' order_matches_plan_line; the id is unique anyway
            "planning.material_requirement_gross_requirement_check", // requirements are worked out by approval, never sent
            "planning.material_requirement_production_plan_line_id_component_item_key", // one requirement per BOM line, and a BOM lists a component once
            "planning.plan_stock_snapshot_on_hand_quantity_check", // copied from stock balances, which can't be negative
            "planning.plan_stock_snapshot_claimed_quantity_check", // worked out by approval from quantities that can't be negative
            "production.production_order_order_no_key", // order numbers are given out under a lock
            "production.production_order_status_check", // statuses change only through the order's actions
            "production.started_order_has_start", // starting always sets the start date
            "production.completed_order_has_finish", // completing always sets the finish date
            "production.production_order_production_order_id_bom_id_key", // only a target for components' foreign key; the id is unique anyway
            "production.production_order_production_order_id_item_id_key", // only a target for receipts' and units' foreign keys; the id is unique anyway
            "production.production_order_production_order_id_routing_id_key", // only a target for operations' foreign key; the id is unique anyway
            "production.production_order_component_required_quantity_check", // worked out from the BOM, rounded up, never sent
            "production.production_order_component_production_order_id_component_it_key", // copied from a BOM, which lists a component once
            "production.production_order_operation_planned_setup_minutes_check", // copied from the routing
            "production.production_order_operation_planned_run_minutes_check", // worked out from the routing
            "production.production_order_operation_status_check", // statuses change only through start and complete
            "production.production_order_operation_production_order_id_routing_oper_key", // copied from a routing, which lists an operation once
            "production.material_movement_movement_type_check", // always PROD_ISSUE or PROD_RETURN, set by the backend
            "production.material_movement_movement_id_key", // IStockPosting posts a new movement for each issue and return
            "production.production_receipt_movement_type_check", // always the column default, PROD_RECEIPT
            "production.production_receipt_movement_id_key", // IStockPosting posts a new movement for each receipt
            "production.item_unit_status_check", // units are IN_STOCK when received and SHIPPED through IItemUnits
            "production.shipped_unit_has_shipment", // IItemUnits sets the status and the shipment together
            "production.only_stock_has_location", // IItemUnits clears the location when it marks a unit shipped
            "production.location_has_day", // a location and its day are always set and cleared together
            "production.unit_with_item", // only a target for the foreign keys of transferred and returned units; the id is unique anyway
            "production.unit_returned_once_per_shipment", // IItemUnits locks the unit, and a returned one no longer has a shipment
            "production.receipt_with_order_and_item", // only a target for units' foreign key; the id is unique anyway
        ]);
}
