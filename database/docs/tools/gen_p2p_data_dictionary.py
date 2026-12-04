#!/usr/bin/env python3
"""Generate docs/p2p-data-dictionary.md from an installed database.

Types, nullability, defaults, keys, checks and triggers are read from the PostgreSQL
catalog (shared helpers in gen_p2m_data_dictionary.py), so the dictionary always matches
the physical schema. Only the meaning of each table, column and trigger is kept here.

Usage (database built with the documented run order, at least through p2p-inventory-bridge.sql):
    PGHOST=127.0.0.1 PGPORT=5432 PGUSER=postgres PGDATABASE=erp \
        python3 database/docs/tools/gen_p2p_data_dictionary.py
"""
import importlib.util
import sys

sys.dont_write_bytecode = True  # importing the shared helpers must not leave __pycache__ in the repo
import pathlib

HERE = pathlib.Path(__file__).resolve().parent
OUT = HERE.parent / "p2p-data-dictionary.md"

_spec = importlib.util.spec_from_file_location("gen_p2m", HERE / "gen_p2m_data_dictionary.py")
base = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(base)

STATUS_PR = "`DRAFT`, `SUBMITTED`, `APPROVED`, `REJECTED`, `CLOSED`, `CANCELLED`"

TABLES = [
    ("purchasing.purchase_requisition", "Internal purchase request raised by a department (PR header).", {
        "requisition_id": "Surrogate requisition identifier",
        "requisition_no": "Business number, e.g. `PR-2026-0001`",
        "department_id": "Requesting department (shared master)",
        "requested_by": "Employee who raised the request",
        "requisition_date": "Date the request was raised",
        "required_by_date": "Date the goods are needed; not before the request date",
        "priority": "`LOW`, `MEDIUM`, `HIGH` or `URGENT`",
        "status": STATUS_PR + "; approval fields are required when `APPROVED`",
        "approved_by": "Employee who approved the request",
        "approved_at": "Approval timestamp",
        "justification": "Business reason for the purchase",
        "notes": "Free-text notes",
        "created_at": "Row creation timestamp",
    }),
    ("purchasing.purchase_requisition_line", "Item and quantity requested on a requisition.", {
        "requisition_line_id": "Surrogate requisition line identifier",
        "requisition_id": "Requisition the line belongs to",
        "line_no": "Line number within the requisition",
        "item_id": "Requested item (shared master)",
        "quantity": "Requested quantity",
        "estimated_unit_cost": "Estimated price per unit",
        "line_total": "Generated: quantity × estimated unit cost",
        "notes": "Free-text notes",
    }),
    ("purchasing.purchase_order", "Purchase order sent to one supplier (PO header).", {
        "order_id": "Surrogate purchase order identifier",
        "po_no": "Business number, e.g. `PO-2026-0001`",
        "requisition_id": "Source requisition, when the PO comes from one",
        "supplier_id": "Supplier the order is placed with; receipts and invoices must use the same supplier",
        "order_date": "Order date",
        "expected_delivery_date": "Promised delivery date; not before the order date",
        "payment_terms_days": "Payment terms in days",
        "currency_code": "ISO 4217 currency code",
        "created_by": "Buyer who created the order",
        "approved_by": "Employee who approved the order",
        "status": "`DRAFT`, `APPROVED`, `SENT`, `PARTIALLY_RECEIVED`, `RECEIVED`, `CLOSED`, `CANCELLED`",
        "shipping_address": "Delivery address",
        "notes": "Free-text notes",
        "created_at": "Row creation timestamp",
    }),
    ("purchasing.purchase_order_line", "Item, quantity and agreed price on a purchase order.", {
        "order_line_id": "Surrogate PO line identifier",
        "order_id": "Purchase order the line belongs to",
        "line_no": "Line number within the order",
        "requisition_line_id": "Requisition line being fulfilled; must be for the same item",
        "item_id": "Ordered item; must be active and purchasable",
        "ordered_quantity": "Ordered quantity",
        "unit_price": "Agreed price per unit",
        "line_total": "Generated: ordered quantity × unit price",
        "notes": "Free-text notes",
    }),
    ("purchasing.goods_receipt", "Delivery received against a purchase order (GR header).", {
        "receipt_id": "Surrogate receipt identifier",
        "receipt_no": "Business number, e.g. `GR-2026-0001`",
        "order_id": "Purchase order being received",
        "supplier_id": "Delivering supplier; must be the PO's supplier",
        "location_id": "Store or warehouse receiving the goods",
        "delivery_note_no": "Supplier delivery note (irsaliye) number",
        "received_on": "Receipt date",
        "received_by": "Employee who received the goods",
        "inspected_by": "Quality-control employee",
        "status": "`RECEIVED`, `INSPECTED`, `POSTED` (stock posted to the ledger) or `CANCELLED`",
        "notes": "Free-text notes",
        "created_at": "Row creation timestamp",
    }),
    ("purchasing.goods_receipt_line", "Quantity received, accepted and rejected for one PO line.", {
        "receipt_line_id": "Surrogate receipt line identifier",
        "receipt_id": "Receipt the line belongs to",
        "line_no": "Line number within the receipt",
        "order_line_id": "PO line received; must belong to the receipt's purchase order",
        "item_id": "Received item; must equal the PO line item",
        "received_quantity": "Quantity delivered",
        "accepted_quantity": "Quantity accepted by inspection",
        "rejected_quantity": "Quantity rejected; accepted + rejected = received",
        "rejection_reason": "Required when any quantity is rejected",
        "notes": "Free-text notes",
    }),
    ("purchasing.supplier_invoice", "Supplier bill for a purchase order.", {
        "invoice_id": "Surrogate invoice identifier",
        "invoice_no": "Supplier invoice number, unique per supplier",
        "supplier_id": "Billing supplier; must be the PO's supplier",
        "order_id": "Purchase order being billed",
        "invoice_date": "Invoice date",
        "due_date": "Payment due date; not before the invoice date",
        "currency_code": "ISO 4217 currency code",
        "subtotal_amount": "Net amount; must equal the sum of the line totals (checked at commit)",
        "tax_amount": "VAT amount",
        "total_amount": "Gross amount = subtotal + tax",
        "recorded_by": "Accounting employee who recorded the invoice",
        "status": "`RECEIVED`, `MATCHED`, `APPROVED_FOR_PAYMENT`, `PARTIALLY_PAID`, `PAID`, `CANCELLED`, `DISPUTED`",
        "notes": "Free-text notes",
        "created_at": "Row creation timestamp",
    }),
    ("purchasing.supplier_invoice_line", "Billed quantity and price for one PO line.", {
        "invoice_line_id": "Surrogate invoice line identifier",
        "invoice_id": "Invoice the line belongs to",
        "line_no": "Line number within the invoice",
        "order_line_id": "PO line billed; must belong to the invoice's purchase order",
        "receipt_line_id": "Receipt line billed; must be a receipt of the same PO line and item",
        "item_id": "Billed item; must equal the PO line item",
        "billed_quantity": "Quantity billed",
        "unit_price": "Billed price per unit",
        "line_total": "Generated: billed quantity × unit price",
        "tax_rate": "VAT rate in percent",
        "notes": "Free-text notes",
    }),
    ("purchasing.three_way_match", "Stored result of comparing a PO line, its receipt and its invoice.", {
        "match_id": "Surrogate match identifier",
        "match_no": "Business number of the match record",
        "invoice_line_id": "Invoice line compared; must be for `order_line_id`",
        "receipt_line_id": "Receipt line compared; must be for `order_line_id`",
        "order_line_id": "PO line compared",
        "matched_on": "Match date",
        "matched_by": "Employee who performed the match",
        "ordered_quantity": "Quantity on the PO line",
        "received_quantity": "Accepted quantity on the receipt line",
        "billed_quantity": "Quantity on the invoice line",
        "po_unit_price": "PO price per unit",
        "invoice_unit_price": "Invoice price per unit",
        "quantity_variance": "Generated: billed − received",
        "price_variance": "Generated: invoice price − PO price",
        "amount_variance": "Generated: billed amount − received amount at PO price",
        "match_status": "`EXACT_MATCH`, `WITHIN_TOLERANCE`, `QUANTITY_MISMATCH`, `PRICE_MISMATCH`, `REJECTED`",
        "is_approved_for_payment": "Invoice line released for payment",
        "variance_notes": "Explanation of any variance",
        "created_at": "Row creation timestamp",
    }),
    ("purchasing.supplier_payment", "Payment made to a supplier.", {
        "payment_id": "Surrogate payment identifier",
        "payment_no": "Business number of the payment",
        "supplier_id": "Supplier paid",
        "payment_date": "Payment date",
        "payment_method": "`BANK_TRANSFER`, `EFT`, `CHECK`, `CREDIT_CARD` or `CASH`",
        "bank_reference": "Bank transaction reference",
        "currency_code": "ISO 4217 currency code",
        "total_paid": "Amount paid",
        "recorded_by": "Accounting employee who recorded the payment",
        "status": "`DRAFT`, `POSTED` or `VOID`",
        "notes": "Free-text notes",
        "created_at": "Row creation timestamp",
    }),
    ("purchasing.supplier_payment_allocation", "Part of a payment applied to one invoice.", {
        "allocation_id": "Surrogate allocation identifier",
        "payment_id": "Payment being applied",
        "invoice_id": "Invoice being settled",
        "allocated_amount": "Amount applied; total per invoice cannot exceed the invoice total",
        "notes": "Free-text notes",
    }),
]

VIEWS = [
    ("purchasing.v_three_way_match_audit", "Live comparison of every invoice line with its PO line and receipt line.", {
        "po_no": "Purchase order number", "supplier_name": "Supplier name", "po_line_no": "PO line number",
        "item_code": "Item code", "item_name": "Item name", "ordered_quantity": "Ordered quantity",
        "po_unit_price": "PO price per unit", "receipt_no": "Receipt number", "delivery_note_no": "Delivery note number",
        "received_quantity": "Received quantity", "accepted_quantity": "Accepted quantity",
        "rejected_quantity": "Rejected quantity", "rejection_reason": "Rejection reason",
        "invoice_no": "Invoice number", "invoice_date": "Invoice date", "billed_quantity": "Billed quantity",
        "billed_unit_price": "Invoice price per unit", "quantity_variance": "Billed − accepted quantity",
        "price_variance": "Invoice price − PO price", "total_variance_amount": "Billed amount − accepted amount at PO price",
        "computed_match_status": "`EXACT_MATCH`, `EXACT_PRICE_PARTIAL_QTY`, `OVERBILLED_QTY_MISMATCH`, `PRICE_MISMATCH` or `VARIANCE_REVIEW`",
    }),
    ("purchasing.supplier_invoice_balance", "Paid amount and open balance of each supplier invoice.", {
        "invoice_id": "Invoice identifier", "invoice_no": "Invoice number", "supplier_id": "Supplier identifier",
        "supplier_name": "Supplier name", "po_no": "Purchase order number", "invoice_date": "Invoice date",
        "due_date": "Due date", "currency_code": "Currency", "subtotal_amount": "Net amount", "tax_amount": "VAT amount",
        "total_amount": "Gross amount", "paid_amount": "Sum of allocations", "balance_due": "Total − paid",
        "payment_status": "`PAID`, `PARTIALLY_PAID` or `UNPAID`",
    }),
    ("purchasing.v_po_fulfillment_status", "Received, rejected and billed quantities per PO line.", {
        "order_id": "Purchase order identifier", "po_no": "Purchase order number", "supplier_id": "Supplier identifier",
        "supplier_name": "Supplier name", "order_line_id": "PO line identifier", "line_no": "PO line number",
        "item_id": "Item identifier", "item_code": "Item code", "item_name": "Item name",
        "ordered_quantity": "Ordered quantity", "received_quantity": "Accepted quantity received so far",
        "rejected_quantity": "Rejected quantity so far", "billed_quantity": "Billed quantity so far",
        "pending_receipt_quantity": "Ordered − accepted", "fulfillment_status": "`FULLY_RECEIVED`, `PARTIALLY_RECEIVED` or `PENDING`",
    }),
]

base.TRIGGERS = {
    "trg_guard_po_line": "The ordered item must be active and purchasable.",
    "trg_gr_line_same_order": "The PO line must belong to the receipt header's purchase order.",
    "trg_inv_line_same_order": "The PO line must belong to the invoice header's purchase order.",
    "trg_invoice_subtotal_header": "At commit, the invoice subtotal must equal the sum of its line totals.",
    "trg_invoice_subtotal_lines": "At commit, the invoice subtotal must equal the sum of its line totals.",
    "trg_guard_payment_allocation": "Payment date not before the invoice date; allocations per invoice cannot exceed its total. Sets the invoice to `PAID` or `PARTIALLY_PAID`.",
    "p2p_freeze_posted_receipt": "Bridge: a `POSTED` receipt cannot be changed or deleted.",
    "p2p_guard_receipt_line_edit": "Bridge: lines of a `POSTED` receipt cannot be added, changed or deleted, and lines cannot move between receipts.",
    "p2p_receipt_stock_complete": "Bridge: at commit, a `POSTED` receipt must have its `P2P_RECEIPT` ledger movements (use `purchasing.post_goods_receipt`).",
}

_base_null_default = base.null_default


def null_default(col):
    """Show stored generated columns as generated rather than as a default."""
    if col.get("generated") == "s":
        return "Generated (stored)"
    return _base_null_default(col)


base.null_default = null_default


def main():
    doc = [
        "# P2P Data Dictionary",
        "",
        "This dictionary describes the installed Purchase to Pay (P2P) schema `purchasing` created by "
        "`sql/p2p_schema.sql`, including the triggers added by `sql/p2p-inventory-bridge.sql`. It is generated "
        "from the PostgreSQL catalog by `tools/gen_p2p_data_dictionary.py`; edit meanings there and regenerate "
        "rather than editing this file. PK is a primary key, FK is a foreign key, UQ is a unique constraint, and "
        "CK is a check constraint. The numbered list under each table gives the exact PostgreSQL definitions.",
        "",
        "The shared master tables `public.department`, `public.employee`, `public.supplier`, `public.item` and "
        "`inventory.stock_location` are used unchanged and are described in `o2c-data-dictionary.md`.",
        "",
        "## Document Flow",
        "",
        "Purchase requisition → purchase order → goods receipt → supplier invoice → three-way match → "
        "supplier payment and allocation. Every document line carries the PO line it refers to, so the chain "
        "is enforced by keys:",
        "",
        "- A PO line orders the same item as its requisition line.",
        "- Receipts and invoices name the PO's own supplier, and their lines belong to that PO.",
        "- An invoice line bills a receipt of the same PO line and item.",
        "- A three-way match compares an invoice line and a receipt line of one PO line.",
        "- An invoice subtotal equals the sum of its lines, and payments never exceed the invoice total.",
        "- Accepted receipt quantities reach stock only through `purchasing.post_goods_receipt` (bridge).",
        "",
    ]
    for rel, description, meanings in TABLES:
        doc += base.table_section(rel, description, meanings)
    for rel, description, meanings in VIEWS:
        doc += base.table_section(rel, description, meanings, is_view=True)
    OUT.write_text("\n".join(doc), encoding="utf-8")
    print(f"wrote {OUT}")


if __name__ == "__main__":
    main()
