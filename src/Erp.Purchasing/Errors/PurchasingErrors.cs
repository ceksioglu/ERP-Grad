using Erp.Purchasing.Resources;
using Erp.Shared.Errors;
using Microsoft.AspNetCore.Http;

namespace Erp.Purchasing.Errors;

/// <summary>Errors of the Purchasing module. Their texts are in Resources/Messages.resx and Messages.tr.resx, keyed by code.</summary>
public static class PurchasingErrors
{
    private static ErpError Error(string code, int status) => new(code, status, typeof(Messages));

    public static readonly ErpError DepartmentNotFound = Error("purchasing_department_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError DepartmentInactive = Error("purchasing_department_inactive", StatusCodes.Status409Conflict);
    public static readonly ErpError ItemNotFound = Error("purchasing_item_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError ItemInactive = Error("purchasing_item_inactive", StatusCodes.Status409Conflict);
    public static readonly ErpError ItemNotPurchasable = Error("item_not_purchasable", StatusCodes.Status409Conflict);
    public static readonly ErpError SupplierNotFound = Error("purchasing_supplier_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError SupplierInactive = Error("purchasing_supplier_inactive", StatusCodes.Status409Conflict);
    public static readonly ErpError QuantityInvalid = Error("purchasing_quantity_invalid", StatusCodes.Status400BadRequest);
    public static readonly ErpError PriceInvalid = Error("purchasing_price_invalid", StatusCodes.Status400BadRequest);
    public static readonly ErpError AmountInvalid = Error("purchasing_amount_invalid", StatusCodes.Status400BadRequest);

    /// <summary>An amount, price or VAT rate with more than two decimals, which the database would round. Arguments: the figure.</summary>
    public static readonly ErpError AmountTooPrecise = Error("purchasing_amount_too_precise", StatusCodes.Status400BadRequest);
    public static readonly ErpError TaxRateInvalid = Error("purchasing_tax_rate_invalid", StatusCodes.Status400BadRequest);
    public static readonly ErpError CurrencyInvalid = Error("purchasing_currency_invalid", StatusCodes.Status400BadRequest);
    public static readonly ErpError RequisitionNotFound = Error("requisition_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError RequisitionLineNotFound = Error("requisition_line_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError RequisitionNotDraft = Error("requisition_not_draft", StatusCodes.Status409Conflict);
    public static readonly ErpError RequisitionNotSubmitted = Error("requisition_not_submitted", StatusCodes.Status409Conflict);
    public static readonly ErpError RequisitionNotApproved = Error("requisition_not_approved", StatusCodes.Status409Conflict);
    public static readonly ErpError RequisitionLineAlreadyOrdered = Error("requisition_line_already_ordered", StatusCodes.Status409Conflict);
    public static readonly ErpError OrderRequisitionLineRepeated = Error("order_requisition_line_repeated", StatusCodes.Status400BadRequest);
    public static readonly ErpError RequisitionNothingLeftToOrder = Error("requisition_nothing_left_to_order", StatusCodes.Status409Conflict);
    public static readonly ErpError RequisitionCannotBeCancelled = Error("requisition_cannot_be_cancelled", StatusCodes.Status409Conflict);
    public static readonly ErpError RequisitionEmpty = Error("requisition_empty", StatusCodes.Status409Conflict);
    public static readonly ErpError RequisitionDatesInvalid = Error("requisition_dates_invalid", StatusCodes.Status400BadRequest);
    public static readonly ErpError RequisitionPriorityInvalid = Error("requisition_priority_invalid", StatusCodes.Status400BadRequest);
    public static readonly ErpError OrderNotFound = Error("purchase_order_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError OrderLineNotFound = Error("purchase_order_line_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError OrderNotDraft = Error("purchase_order_not_draft", StatusCodes.Status409Conflict);
    public static readonly ErpError OrderNotApproved = Error("purchase_order_not_approved", StatusCodes.Status409Conflict);
    public static readonly ErpError OrderNotOpen = Error("purchase_order_not_open", StatusCodes.Status409Conflict);
    public static readonly ErpError InspectorNotActive = Error("receipt_inspector_not_active", StatusCodes.Status409Conflict);
    public static readonly ErpError OrderEmpty = Error("purchase_order_empty", StatusCodes.Status409Conflict);
    public static readonly ErpError OrderHasReceipts = Error("purchase_order_has_receipts", StatusCodes.Status409Conflict);
    public static readonly ErpError OrderHasInvoices = Error("purchase_order_has_invoices", StatusCodes.Status409Conflict);
    public static readonly ErpError OrderCannotBeClosed = Error("purchase_order_cannot_be_closed", StatusCodes.Status409Conflict);
    public static readonly ErpError OrderCannotBeCancelled = Error("purchase_order_cannot_be_cancelled", StatusCodes.Status409Conflict);
    public static readonly ErpError OrderDatesInvalid = Error("purchase_order_dates_invalid", StatusCodes.Status400BadRequest);
    public static readonly ErpError PaymentTermsInvalid = Error("purchase_order_payment_terms_invalid", StatusCodes.Status400BadRequest);
    public static readonly ErpError OrderItemDiffersFromRequisition = Error("order_item_differs_from_requisition", StatusCodes.Status409Conflict);
    public static readonly ErpError OrderPriceRequired = Error("purchase_order_price_required", StatusCodes.Status400BadRequest);
    public static readonly ErpError ReceiptNotFound = Error("goods_receipt_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError ReceiptLineNotFound = Error("goods_receipt_line_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError ReceiptBeforeOrderDate = Error("receipt_before_order_date", StatusCodes.Status409Conflict);
    public static readonly ErpError ReceiptLineNotOnOrder = Error("receipt_line_not_on_order", StatusCodes.Status400BadRequest);
    public static readonly ErpError ReceiptLineRepeated = Error("receipt_line_repeated", StatusCodes.Status400BadRequest);
    public static readonly ErpError ReceiptLineEmpty = Error("receipt_line_empty", StatusCodes.Status400BadRequest);
    public static readonly ErpError RejectionReasonRequired = Error("rejection_reason_required", StatusCodes.Status400BadRequest);
    public static readonly ErpError ReceiptExceedsOrdered = Error("receipt_exceeds_ordered", StatusCodes.Status409Conflict);
    public static readonly ErpError InvoiceNotFound = Error("supplier_invoice_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError InvoiceNumberTaken = Error("supplier_invoice_number_taken", StatusCodes.Status409Conflict);
    public static readonly ErpError InvoiceDueBeforeIssue = Error("supplier_invoice_due_before_issue", StatusCodes.Status400BadRequest);

    /// <summary>PUR-9: an invoice dated before its order. Arguments: invoice date, order number, order date.</summary>
    public static readonly ErpError InvoiceBeforeOrder = Error("supplier_invoice_before_order", StatusCodes.Status409Conflict);
    public static readonly ErpError InvoiceNotOpen = Error("supplier_invoice_not_open", StatusCodes.Status409Conflict);
    public static readonly ErpError InvoiceEmpty = Error("supplier_invoice_empty", StatusCodes.Status409Conflict);
    public static readonly ErpError InvoiceStatusInvalid = Error("supplier_invoice_status_invalid", StatusCodes.Status409Conflict);
    public static readonly ErpError InvoiceHasSettlements = Error("supplier_invoice_has_settlements", StatusCodes.Status409Conflict);
    public static readonly ErpError InvoiceLineNotOnOrder = Error("invoice_line_not_on_order", StatusCodes.Status400BadRequest);
    public static readonly ErpError InvoiceExceedsAccepted = Error("invoice_exceeds_accepted", StatusCodes.Status409Conflict);
    public static readonly ErpError ThreeWayMatchFailed = Error("three_way_match_failed", StatusCodes.Status409Conflict);
    public static readonly ErpError InvoiceNotApproved = Error("invoice_not_approved", StatusCodes.Status409Conflict);
    public static readonly ErpError InvoiceDisputed = Error("invoice_disputed", StatusCodes.Status409Conflict);
    public static readonly ErpError InvoiceOrderLineOverbilled = Error("invoice_order_line_overbilled", StatusCodes.Status409Conflict);
    public static readonly ErpError PaymentSupplierMismatch = Error("payment_supplier_mismatch", StatusCodes.Status409Conflict);
    public static readonly ErpError PaymentBeforeInvoice = Error("payment_before_invoice", StatusCodes.Status409Conflict);
    public static readonly ErpError PaymentExceedsBalance = Error("payment_exceeds_balance", StatusCodes.Status409Conflict);
    public static readonly ErpError RefundExceedsOverpaid = Error("refund_exceeds_overpaid", StatusCodes.Status409Conflict);

    /// <summary>PUR-19: a refund that isn't wholly assigned to invoices. Arguments: refund amount, allocated amount.</summary>
    public static readonly ErpError RefundNotAllocated = Error("refund_not_allocated", StatusCodes.Status409Conflict);
    public static readonly ErpError PaymentNotAllocated = Error("payment_not_allocated", StatusCodes.Status409Conflict);
    public static readonly ErpError AllocationExceedsPayment = Error("allocation_exceeds_payment", StatusCodes.Status409Conflict);
    public static readonly ErpError PaymentAllocationsRequired = Error("payment_allocations_required", StatusCodes.Status400BadRequest);
    public static readonly ErpError PaymentInvoiceRepeated = Error("payment_invoice_repeated", StatusCodes.Status400BadRequest);
    public static readonly ErpError PaymentMethodInvalid = Error("payment_method_invalid", StatusCodes.Status400BadRequest);
    public static readonly ErpError PaymentTypeInvalid = Error("payment_type_invalid", StatusCodes.Status400BadRequest);
    public static readonly ErpError PaymentNotFound = Error("supplier_payment_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError PaymentAlreadyReversed = Error("supplier_payment_already_reversed", StatusCodes.Status409Conflict);
    public static readonly ErpError ReversalLeavesRefund = Error("reversal_leaves_refund", StatusCodes.Status409Conflict);
    public static readonly ErpError PaymentReversalFinal = Error("supplier_payment_reversal_final", StatusCodes.Status409Conflict);
    public static readonly ErpError CreditNoteNotFound = Error("credit_note_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError CreditNoteNumberTaken = Error("credit_note_number_taken", StatusCodes.Status409Conflict);

    /// <summary>PUR-19: a credit note dated before the invoice it credits. Arguments: credit note date, invoice number, invoice date.</summary>
    public static readonly ErpError CreditNoteBeforeInvoice = Error("credit_note_before_invoice", StatusCodes.Status409Conflict);
    public static readonly ErpError CreditNoteExceedsTotal = Error("credit_note_exceeds_total", StatusCodes.Status409Conflict);
    public static readonly ErpError CreditNoteAlreadyReversed = Error("credit_note_already_reversed", StatusCodes.Status409Conflict);
    public static readonly ErpError CreditNoteReversalFinal = Error("credit_note_reversal_final", StatusCodes.Status409Conflict);
    public static readonly ErpError CreditNoteReturnInvalid = Error("credit_note_return_invalid", StatusCodes.Status409Conflict);

    /// <summary>PUR-12: a credit note that credits less than the returns it would settle. Arguments: note subtotal, returns' value.</summary>
    public static readonly ErpError CreditNoteBelowReturns = Error("credit_note_below_returns", StatusCodes.Status409Conflict);
    public static readonly ErpError ReturnExceedsAccepted = Error("return_exceeds_accepted", StatusCodes.Status409Conflict);
    public static readonly ErpError ReturnNothingAccepted = Error("return_nothing_accepted", StatusCodes.Status409Conflict);
    public static readonly ErpError ReturnNotFound = Error("purchase_return_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError ReturnBeforeReceipt = Error("return_before_receipt", StatusCodes.Status409Conflict);

    /// <summary>The error each purchasing constraint turns into (backend-rules.md rule 6).</summary>
    public static readonly ConstraintErrors Constraints = new(
        new Dictionary<string, ErpError>
        {
            // Limits on running totals: the handlers check first, these catch what slips past (PUR-7, PUR-11, PUR-15, PUR-18, PUR-19).
            ["purchasing.received_within_ordered"] = ReceiptExceedsOrdered,
            ["purchasing.billed_within_accepted"] = InvoiceExceedsAccepted,
            ["purchasing.returned_within_accepted"] = ReturnExceedsAccepted,
            ["purchasing.paid_within_total"] = PaymentExceedsBalance,
            ["purchasing.credited_within_total"] = CreditNoteExceedsTotal,
            ["purchasing.refunded_within_overpaid"] = RefundExceedsOverpaid,
            ["purchasing.allocated_within_payment"] = AllocationExceedsPayment,
            ["purchasing.paid_invoice_has_approver"] = InvoiceNotApproved, // PUR-13

            // Receipts (PUR-6)
            ["purchasing.receipt_line_not_empty"] = ReceiptLineEmpty,
            ["purchasing.rejection_has_reason"] = RejectionReasonRequired,
            ["purchasing.goods_receipt_line_accepted_quantity_check"] = QuantityInvalid,
            ["purchasing.goods_receipt_line_rejected_quantity_check"] = QuantityInvalid,

            // Requisitions and orders
            ["purchasing.requisition_dates"] = RequisitionDatesInvalid,
            ["purchasing.purchase_requisition_priority_check"] = RequisitionPriorityInvalid,
            ["purchasing.purchase_requisition_line_quantity_check"] = QuantityInvalid,
            ["purchasing.purchase_requisition_line_estimated_unit_cost_check"] = PriceInvalid,
            ["purchasing.purchase_order_dates"] = OrderDatesInvalid,
            ["purchasing.purchase_order_payment_terms_days_check"] = PaymentTermsInvalid,
            ["purchasing.purchase_order_currency_code_check"] = CurrencyInvalid,
            ["purchasing.purchase_order_line_quantity_check"] = QuantityInvalid,
            ["purchasing.purchase_order_line_unit_price_check"] = PriceInvalid,
            ["purchasing.order_matches_requisition"] = OrderItemDiffersFromRequisition, // PUR-2

            // Invoices and credit notes (PUR-9, PUR-11)
            ["purchasing.supplier_invoice_number_used_once"] = InvoiceNumberTaken, // PUR-9, among invoices that aren't cancelled
            ["purchasing.due_after_issue"] = InvoiceDueBeforeIssue,
            ["purchasing.supplier_invoice_line_quantity_check"] = QuantityInvalid,
            ["purchasing.supplier_invoice_line_unit_price_check"] = PriceInvalid,
            ["purchasing.supplier_invoice_line_tax_rate_check"] = TaxRateInvalid,
            ["purchasing.invoice_line_matches_receipt"] = InvoiceLineNotOnOrder,
            ["purchasing.supplier_credit_note_supplier_id_credit_note_no_key"] = CreditNoteNumberTaken, // PUR-9, per supplier
            ["purchasing.supplier_credit_note_reverses_credit_note_id_key"] = CreditNoteAlreadyReversed,
            ["purchasing.supplier_credit_note_subtotal_amount_check"] = AmountInvalid,
            ["purchasing.supplier_credit_note_tax_amount_check"] = AmountInvalid,

            // Payments (PUR-14, PUR-16)
            ["purchasing.supplier_payment_amount_check"] = AmountInvalid,
            ["purchasing.supplier_payment_allocation_amount_check"] = AmountInvalid,
            ["purchasing.supplier_payment_currency_code_check"] = CurrencyInvalid,
            ["purchasing.supplier_payment_payment_method_check"] = PaymentMethodInvalid,
            ["purchasing.supplier_payment_payment_type_check"] = PaymentTypeInvalid,
            ["purchasing.supplier_payment_reverses_payment_id_key"] = PaymentAlreadyReversed,
            ["purchasing.allocation_matches_invoice"] = PaymentSupplierMismatch,
        },
        Unmapped:
        [
            // A request can't break these: the backend sets the values.
            "purchasing.accepted_goods_have_movement", // the receipt handler posts a movement exactly for accepted goods
            "purchasing.approved_requisition_has_approver", // approving sets approved_by to the caller
            "purchasing.approved_order_has_approver", // approving sets approved_by to the caller
            "purchasing.approved_invoice_has_approver", // approving sets approved_by to the caller
            "purchasing.purchase_requisition_status_check", // statuses are set by the handlers
            "purchasing.purchase_order_status_check", // statuses are set by the handlers
            "purchasing.supplier_invoice_status_check", // statuses are set by the handlers
            "purchasing.supplier_invoice_subtotal_amount_check", // totals are summed from the lines (PUR-10)
            "purchasing.supplier_invoice_tax_amount_check", // totals are summed from the lines (PUR-10)
            "purchasing.goods_receipt_line_movement_type_check", // always the column default, RECEIPT
            "purchasing.purchase_return_movement_type_check", // always the column default, PURCHASE_RETURN
            "purchasing.goods_receipt_line_movement_id_key", // IStockPosting posts a new movement for each line
            "purchasing.purchase_return_movement_id_key", // IStockPosting posts a new movement for each return

            // Numbers the backend hands out, under a lock.
            "purchasing.purchase_requisition_requisition_no_key",
            "purchasing.purchase_order_order_no_key",
            "purchasing.goods_receipt_receipt_no_key",
            "purchasing.supplier_payment_payment_no_key",
            "purchasing.purchase_requisition_line_line_no_check",
            "purchasing.purchase_requisition_line_requisition_id_line_no_key",
            "purchasing.purchase_order_line_line_no_check",
            "purchasing.purchase_order_line_order_id_line_no_key",
            "purchasing.goods_receipt_line_line_no_check",
            "purchasing.goods_receipt_line_receipt_id_line_no_key",
            "purchasing.supplier_invoice_line_line_no_check",
            "purchasing.supplier_invoice_line_invoice_id_line_no_key",

            // Only targets for composite foreign keys; the primary key is unique anyway.
            "purchasing.purchase_requisition_line_requisition_line_id_item_id_key",
            "purchasing.purchase_order_order_id_supplier_id_currency_code_key",
            "purchasing.purchase_order_line_order_line_id_order_id_item_id_key",
            "purchasing.goods_receipt_receipt_id_order_id_location_id_key",
            "purchasing.goods_receipt_line_receipt_line_id_order_id_item_id_key",
            "purchasing.supplier_invoice_invoice_id_order_id_key",
            "purchasing.supplier_invoice_invoice_id_supplier_id_currency_code_key",
            "purchasing.supplier_credit_note_credit_note_id_invoice_id_subtotal_amo_key",
            "purchasing.supplier_credit_note_credit_note_id_order_id_key",
            "purchasing.supplier_payment_payment_id_supplier_id_currency_code_key",
            "purchasing.supplier_payment_payment_id_supplier_id_currency_code_payme_key",

            // Supplier price lists come from SQL scripts; no endpoint writes purchasing.item_supplier yet.
            "purchasing.item_supplier_currency_code_check",
            "purchasing.item_supplier_lead_time_days_check",
            "purchasing.item_supplier_min_order_quantity_check",
            "purchasing.item_supplier_unit_price_check",
        ]);
}
