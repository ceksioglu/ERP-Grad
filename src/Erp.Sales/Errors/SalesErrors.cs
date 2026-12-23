using Erp.Sales.Features.Orders;
using Erp.Sales.Resources;
using Erp.Shared.Errors;

namespace Erp.Sales.Errors;

internal static class SalesErrors
{
    internal static readonly ErpError InvalidReportWeek = new("sales_invalid_report_week", 400, typeof(Messages));
    internal static readonly ErpError ShipmentDocumentRequired = new("sales_shipment_document_required", 409, typeof(Messages));
    internal static readonly ErpError ShipmentAssigneeIneligible = new("sales_shipment_assignee_ineligible", 409, typeof(Messages));
    internal static readonly ErpError ShipmentReassignmentForbidden = new("sales_shipment_reassignment_forbidden", 403, typeof(Messages));
    internal static readonly ErpError ShipmentPreparationInvalid = new("sales_shipment_preparation_invalid", 409, typeof(Messages));
    internal static readonly ErpError ShipmentResponsibleOnly = new("sales_shipment_responsible_only", 403, typeof(Messages));
    internal static readonly ErpError ShipmentAlreadyCompleted = new("sales_shipment_already_completed", 409, typeof(Messages));
    internal static readonly ErpError ShipmentDocumentNotFound = new("sales_shipment_document_not_found", 404, typeof(Messages));
    internal static readonly ErpError CancellationRequiresConfirmedOrder = new("sales_cancellation_requires_confirmed_order", 409, typeof(Messages));
    internal static readonly ErpError CancellationShipmentExists = new("sales_cancellation_shipment_exists", 409, typeof(Messages));
    internal static readonly ErpError CancellationProductionPlan = new("sales_cancellation_production_plan", 409, typeof(Messages));
    internal static readonly ErpError OrderNotFound = new("sales_order_not_found", 404, typeof(Messages));
    internal static readonly ErpError LineNotFound = new("sales_order_line_not_found", 404, typeof(Messages));
    internal static readonly ErpError CustomerNotFound = new("sales_customer_not_found", 404, typeof(Messages));
    internal static readonly ErpError CustomerInactive = new("sales_customer_inactive", 409, typeof(Messages));
    internal static readonly ErpError ItemNotFound = new("sales_item_not_found", 404, typeof(Messages));
    internal static readonly ErpError OrderNotDraft = new("sales_order_not_draft", 409, typeof(Messages));
    internal static readonly ErpError EmptyOrder = new("empty_sales_order", 409, typeof(Messages));
    internal static readonly ErpError ItemInactive = new("sales_item_inactive", 409, typeof(Messages));
    internal static readonly ErpError ItemNotSellable = new("sales_item_not_sellable", 409, typeof(Messages));
    internal static readonly ErpError InvalidPrecision = new("sales_line_invalid_precision", 400, typeof(Messages));
    internal static readonly ErpError InvalidOrder = new("sales_order_invalid", 400, typeof(Messages));

    internal static readonly ErpError ShipmentOrderNotConfirmed = new("shipment_order_not_confirmed", 409, typeof(Messages));
    internal static readonly ErpError ShipmentDate = new("shipment_posting_date", 400, typeof(Messages));
    internal static readonly ErpError ShipmentOverOrder = new("shipment_over_order", 409, typeof(Messages));

    internal static readonly ErpError PlannedWithinOrdered = new("planned_within_ordered", 409, typeof(Messages));
    internal static readonly ErpError InvalidPlannedQuantityPrecision = new("sales_planned_quantity_invalid_precision", 400, typeof(Messages));
    internal static readonly ErpError InvoiceNotFound = new("sales_invoice_not_found", 404, typeof(Messages));
    internal static readonly ErpError InvoiceInvalidLines = new("sales_invoice_invalid_lines", 400, typeof(Messages));
    internal static readonly ErpError InvoiceDate = new("sales_invoice_date", 400, typeof(Messages));
    internal static readonly ErpError InvoiceOrderNotConfirmed = new("sales_invoice_order_not_confirmed", 409, typeof(Messages));
    internal static readonly ErpError InvoiceUnsupportedShipment = new("sales_invoice_unsupported_shipment", 409, typeof(Messages));
    internal static readonly ErpError InvoiceOverShipped = new("sales_invoice_over_shipped", 409, typeof(Messages));
    internal static readonly ErpError InvoiceNoTaken = new("sales_invoice_no_taken", 409, typeof(Messages));

    internal static readonly ErpError PaymentNotFound = new("sales_payment_not_found", 404, typeof(Messages));
    internal static readonly ErpError PaymentInvalid = new("sales_payment_invalid", 400, typeof(Messages));
    internal static readonly ErpError PaymentDate = new("sales_payment_date", 400, typeof(Messages));
    internal static readonly ErpError PaymentInvoiceNotIssued = new("sales_payment_invoice_not_issued", 409, typeof(Messages));
    internal static readonly ErpError PaymentOverBalance = new("sales_payment_over_balance", 409, typeof(Messages));
    internal static readonly ErpError PaymentReversalUnavailable = new("sales_payment_reversal_unavailable", 409, typeof(Messages));
    internal static readonly ErpError PaymentNoTaken = new("sales_payment_no_taken", 409, typeof(Messages));

    internal static readonly ErpError AdjustmentInvalid = new("sales_adjustment_invalid", 400, typeof(Messages));
    internal static readonly ErpError AdjustmentDate = new("sales_adjustment_date", 400, typeof(Messages));
    internal static readonly ErpError ReturnLineNotBilled = new("sales_return_line_not_billed", 409, typeof(Messages));
    internal static readonly ErpError ReturnOverQuantity = new("sales_return_over_quantity", 409, typeof(Messages));
    internal static readonly ErpError CreditOverInvoice = new("sales_credit_over_invoice", 409, typeof(Messages));
    internal static readonly ErpError CreditNotFound = new("sales_credit_not_found", 404, typeof(Messages));
    internal static readonly ErpError CreditNoTaken = new("sales_credit_no_taken", 409, typeof(Messages));
    internal static readonly ErpError RefundOverpaid = new("sales_refund_overpaid", 409, typeof(Messages));
    internal static readonly ErpError ShipmentNotFound = new("sales_shipment_not_found", 404, typeof(Messages));
    internal static readonly ErpError ShipmentAlreadyBilled = new("sales_shipment_already_billed", 409, typeof(Messages));

    internal static readonly ErpError InvalidCurrency = new("sales_order_currency_invalid", 400, typeof(Messages));
    internal static readonly ErpError OrderNoTaken = new("sales_order_no_taken", 409, typeof(Messages));
    internal static readonly ErpError InvalidOrderLineRange = new("sales_order_line_invalid_range", 400, typeof(Messages));
    internal static readonly ErpError ShipmentPreparedQuantityInvalid = new("sales_shipment_prepared_quantity_invalid", 400, typeof(Messages));

    internal static readonly ErpError InvoiceCancelRequiresFullCredit = new("sales_invoice_cancel_requires_full_credit", 409, typeof(Messages));
    internal static readonly ErpError InvoiceCancelHasPayments = new("sales_invoice_cancel_has_payments", 409, typeof(Messages));
    internal static readonly ErpError InvoiceCorrectionHasReturn = new("sales_invoice_correction_has_return", 409, typeof(Messages));
    internal static readonly ErpError CreditReversalUnavailable = new("sales_credit_reversal_unavailable", 409, typeof(Messages));
    internal static readonly ErpError CreditReversalLeavesRefund = new("sales_credit_reversal_leaves_refund", 409, typeof(Messages));
    internal static readonly ErpError CreditReversalLeavesReturnShort = new("sales_credit_reversal_leaves_return_short", 409, typeof(Messages));

    internal static readonly ConstraintErrors Constraints = new(new Dictionary<string, ErpError>
    {
        ["sales.customer_invoice_invoice_no_key"] = InvoiceNoTaken,
        ["sales.customer_payment_payment_no_key"] = PaymentNoTaken,
        ["sales.credit_note_credit_note_no_key"] = CreditNoTaken,

        // Keep the domain response if the database catches a limit during concurrent writes.
        ["sales.planned_within_ordered"] = PlannedWithinOrdered,
        ["sales.shipped_within_ordered"] = ShipmentOverOrder,
        ["sales.invoiced_within_shipped"] = InvoiceOverShipped,
        ["sales.returned_within_shipped"] = ReturnOverQuantity,
        ["sales.paid_within_total"] = PaymentOverBalance,
        ["sales.credited_within_total"] = CreditOverInvoice,
        ["sales.refunded_within_overpaid"] = RefundOverpaid,
        ["sales.due_after_issue"] = InvoiceDate,
        ["sales.cancelled_invoice_is_credited"] = InvoiceCancelRequiresFullCredit,
        ["sales.credit_note_reverses_credit_note_id_key"] = CreditReversalUnavailable,
        ["sales.customer_payment_reverses_payment_id_key"] = PaymentReversalUnavailable,

        // Request-owned input checks.
        ["sales.credit_note_subtotal_amount_check"] = AdjustmentInvalid,
        ["sales.credit_note_tax_amount_check"] = AdjustmentInvalid,
        ["sales.customer_invoice_line_quantity_check"] = InvoiceInvalidLines,
        ["sales.customer_payment_amount_check"] = PaymentInvalid,
        ["sales.sales_order_currency_code_check"] = InvalidCurrency,
        ["sales.sales_order_order_no_key"] = OrderNoTaken,
        ["sales.sales_order_line_quantity_check"] = InvalidOrderLineRange,
        ["sales.sales_order_line_tax_rate_check"] = InvalidOrderLineRange,
        ["sales.sales_order_line_unit_price_check"] = InvalidOrderLineRange,
        ["sales.shipment_document_prepared_quantity_check"] = ShipmentPreparedQuantityInvalid,
    },
    Unmapped:
    [
        // Reachable today only through a server invariant failure, not valid API input.
        "sales.credit_note_credit_note_id_invoice_id_subtotal_amount_tax_a_key", // Identity credit_note_id already unique; target for same-invoice, same-amount reversal FK.
        "sales.credit_note_credit_note_id_order_id_key", // Identity credit_note_id already unique; target for the return-to-credit/order FK.
        "sales.customer_invoice_invoice_id_order_id_key", // Identity invoice_id already unique; target for invoice-line and credit-note order FKs.
        "sales.customer_payment_payment_id_invoice_id_payment_type_amount_key", // Identity payment_id already unique; target for matching reversal invoice/type/amount.
        "sales.sales_order_line_order_line_id_item_id_key", // Identity order_line_id already unique; target for the shipment/order-item FK.
        "sales.sales_order_line_order_line_id_order_id_item_id_key", // Identity order_line_id already unique; target for documents, invoices, and returns.
        "sales.shipment_shipment_id_item_id_key", // Identity shipment_id already unique; target for references that also bind item_id.
        "sales.customer_invoice_line_line_no_check", // Invoice handler allocates 1-based positions from validated rows.
        "sales.customer_invoice_line_invoice_id_line_no_key", // Fresh generated invoice ID and incrementing local line positions.
        "sales.sales_order_line_line_no_check", // Order handler derives the next positive position; no API ordinal field.
        "sales.sales_order_line_order_id_line_no_key", // Parent order lock serializes MAX(line_no)+1 for adds; edits do not change the position.
        "sales.customer_invoice_status_check", // Issue sets ISSUED; request contains no status.
        "sales.customer_payment_payment_type_check", // Posting handlers set PAYMENT or REFUND; reversals copy the original PAYMENT or REFUND type.
        "sales.sales_order_status_check", // Order handlers choose DRAFT or CONFIRMED; database also reserves CANCELLED.
        "sales.sales_return_movement_type_check", // Return writer supplies SALE_RETURN, not a caller-selected movement type.
        "sales.shipment_movement_type_check", // Shipment posting supplies SALE_ISSUE, not a caller-selected movement type.
        "sales.customer_invoice_subtotal_amount_check", // Sum of nonnegative rounded line totals from validated quantities and stored unit prices.
        "sales.customer_invoice_tax_amount_check", // Sum of nonnegative rounded line tax from stored rates and quantities.
        "sales.customer_invoice_line_tax_rate_check", // Copied from the validated stored order line, not accepted by invoice request.
        "sales.customer_invoice_line_unit_price_check", // Copied from the validated stored order line, not accepted by invoice request.
        "sales.return_with_item", // Identity return_id already unique; target for returned units' foreign key.
        "sales.sales_return_movement_id_key", // Return handler links newly posted inventory movements; request cannot select an existing movement ID.
        "sales.shipment_movement_id_key", // Completion links a newly posted stock movement, not a caller-supplied movement ID.
        "sales.shipment_document_shipment_id_key", // Completion creates a new shipment under order lock; repeat completion is rejected or replayed.
        "sales.shipment_document_check", // Locked prepare/complete select state, check actual quantity and responsible actor, and set completion fields atomically.
        "sales.shipment_document_reassignment_check", // Locked reassignment returns the current document without audit insert if the assignee is unchanged.
    ]);

    internal static void Ensure(SalesOrderRules.Rejection? rejection)
    {
        if (rejection is null)
            return;
        throw new ErpException(rejection switch
        {
            SalesOrderRules.Rejection.MustStartAsDraft => InvalidOrder,
            SalesOrderRules.Rejection.OrderIsNotDraft => OrderNotDraft,
            SalesOrderRules.Rejection.EmptyOrder => EmptyOrder,
            SalesOrderRules.Rejection.LineBelongsToAnotherOrder => LineNotFound,
            SalesOrderRules.Rejection.ItemIsInactive => ItemInactive,
            SalesOrderRules.Rejection.ItemIsNotSellable => ItemNotSellable,
            _ => throw new ArgumentOutOfRangeException(nameof(rejection)),
        });
    }
}
