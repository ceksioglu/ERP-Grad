# P2P Data Dictionary

This dictionary describes the installed Purchase to Pay (P2P) schema `purchasing` created by `sql/p2p_schema.sql`, including the triggers added by `sql/p2p-inventory-bridge.sql`. It is generated from the PostgreSQL catalog by `tools/gen_p2p_data_dictionary.py`; edit meanings there and regenerate rather than editing this file. PK is a primary key, FK is a foreign key, UQ is a unique constraint, and CK is a check constraint. The numbered list under each table gives the exact PostgreSQL definitions.

The shared master tables `public.department`, `public.employee`, `public.supplier`, `public.item` and `inventory.stock_location` are used unchanged and are described in `o2c-data-dictionary.md`.

## Document Flow

Purchase requisition → purchase order → goods receipt → supplier invoice → three-way match → supplier payment and allocation. Every document line carries the PO line it refers to, so the chain is enforced by keys:

- A PO line orders the same item as its requisition line.
- Receipts and invoices name the PO's own supplier, and their lines belong to that PO.
- An invoice line bills a receipt of the same PO line and item.
- A three-way match compares an invoice line and a receipt line of one PO line.
- An invoice subtotal equals the sum of its lines, and payments never exceed the invoice total.
- Accepted receipt quantities reach stock only through `purchasing.post_goods_receipt` (bridge).

## `purchasing.purchase_requisition`

Internal purchase request raised by a department (PR header).

| Column | PostgreSQL type | Null and default | Keys and checks | Meaning |
| --- | --- | --- | --- | --- |
| `requisition_id` | `integer` | Required, generated identity | PK 1 | Surrogate requisition identifier |
| `requisition_no` | `character varying(24)` | Required | UQ 5 | Business number, e.g. `PR-2026-0001` |
| `department_id` | `integer` | Required | FK 3 | Requesting department (shared master) |
| `requested_by` | `integer` | Required | FK 4 | Employee who raised the request |
| `requisition_date` | `date` | Required, default `CURRENT_DATE` | CK 9 | Date the request was raised |
| `required_by_date` | `date` | Required | CK 9 | Date the goods are needed; not before the request date |
| `priority` | `character varying(10)` | Required, default `'MEDIUM'` | CK 7 | `LOW`, `MEDIUM`, `HIGH` or `URGENT` |
| `status` | `character varying(15)` | Required, default `'DRAFT'` | CK 6, CK 8 | `DRAFT`, `SUBMITTED`, `APPROVED`, `REJECTED`, `CLOSED`, `CANCELLED`; approval fields are required when `APPROVED` |
| `approved_by` | `integer` | Nullable | FK 2, CK 6 | Employee who approved the request |
| `approved_at` | `timestamp with time zone` | Nullable | CK 6 | Approval timestamp |
| `justification` | `text` | Nullable | — | Business reason for the purchase |
| `notes` | `text` | Nullable | — | Free-text notes |
| `created_at` | `timestamp with time zone` | Required, default `CURRENT_TIMESTAMP` | — | Row creation timestamp |

1. `PRIMARY KEY (requisition_id)`
2. `FOREIGN KEY (approved_by) REFERENCES public.employee(employee_id)`
3. `FOREIGN KEY (department_id) REFERENCES public.department(department_id)`
4. `FOREIGN KEY (requested_by) REFERENCES public.employee(employee_id)`
5. `UNIQUE (requisition_no)`
6. `CHECK (((((status)::text = 'APPROVED'::text) AND (approved_by IS NOT NULL) AND (approved_at IS NOT NULL)) OR ((status)::text <> 'APPROVED'::text)))`
7. `CHECK (((priority)::text = ANY ((ARRAY['LOW'::character varying, 'MEDIUM'::character varying, 'HIGH'::character varying, 'URGENT'::character varying])::text[])))`
8. `CHECK (((status)::text = ANY ((ARRAY['DRAFT'::character varying, 'SUBMITTED'::character varying, 'APPROVED'::character varying, 'REJECTED'::character varying, 'CLOSED'::character varying, 'CANCELLED'::character varying])::text[])))`
9. `CHECK ((required_by_date >= requisition_date))`

## `purchasing.purchase_requisition_line`

Item and quantity requested on a requisition.

| Column | PostgreSQL type | Null and default | Keys and checks | Meaning |
| --- | --- | --- | --- | --- |
| `requisition_line_id` | `integer` | Required, generated identity | PK 1, UQ 5 | Surrogate requisition line identifier |
| `requisition_id` | `integer` | Required | FK 3, UQ 4 | Requisition the line belongs to |
| `line_no` | `integer` | Required | UQ 4, CK 8 | Line number within the requisition |
| `item_id` | `integer` | Required | FK 2, UQ 5 | Requested item (shared master) |
| `quantity` | `numeric(12,3)` | Required | CK 7 | Requested quantity |
| `estimated_unit_cost` | `numeric(12,2)` | Nullable | CK 6 | Estimated price per unit |
| `line_total` | `numeric(22,2)` | Generated (stored) | — | Generated: quantity × estimated unit cost |
| `notes` | `text` | Nullable | — | Free-text notes |

1. `PRIMARY KEY (requisition_line_id)`
2. `FOREIGN KEY (item_id) REFERENCES public.item(item_id)`
3. `FOREIGN KEY (requisition_id) REFERENCES purchasing.purchase_requisition(requisition_id) ON DELETE CASCADE`
4. `UNIQUE (requisition_id, line_no)`
5. `UNIQUE (requisition_line_id, item_id)`
6. `CHECK (((estimated_unit_cost >= (0)::numeric) AND (estimated_unit_cost <> 'NaN'::numeric)))`
7. `CHECK (((quantity > (0)::numeric) AND (quantity <> 'NaN'::numeric)))`
8. `CHECK ((line_no > 0))`

## `purchasing.purchase_order`

Purchase order sent to one supplier (PO header).

| Column | PostgreSQL type | Null and default | Keys and checks | Meaning |
| --- | --- | --- | --- | --- |
| `order_id` | `integer` | Required, generated identity | PK 1, UQ 6 | Surrogate purchase order identifier |
| `po_no` | `character varying(24)` | Required | UQ 7 | Business number, e.g. `PO-2026-0001` |
| `requisition_id` | `integer` | Nullable | FK 4 | Source requisition, when the PO comes from one |
| `supplier_id` | `integer` | Required | FK 5, UQ 6 | Supplier the order is placed with; receipts and invoices must use the same supplier |
| `order_date` | `date` | Required, default `CURRENT_DATE` | CK 10 | Order date |
| `expected_delivery_date` | `date` | Required | CK 10 | Promised delivery date; not before the order date |
| `payment_terms_days` | `integer` | Required, default `30` | CK 11 | Payment terms in days |
| `currency_code` | `character varying(3)` | Required, default `'TRY'` | CK 8 | ISO 4217 currency code |
| `created_by` | `integer` | Required | FK 3 | Buyer who created the order |
| `approved_by` | `integer` | Nullable | FK 2 | Employee who approved the order |
| `status` | `character varying(20)` | Required, default `'DRAFT'` | CK 9 | `DRAFT`, `APPROVED`, `SENT`, `PARTIALLY_RECEIVED`, `RECEIVED`, `CLOSED`, `CANCELLED` |
| `shipping_address` | `text` | Nullable | — | Delivery address |
| `notes` | `text` | Nullable | — | Free-text notes |
| `created_at` | `timestamp with time zone` | Required, default `CURRENT_TIMESTAMP` | — | Row creation timestamp |

1. `PRIMARY KEY (order_id)`
2. `FOREIGN KEY (approved_by) REFERENCES public.employee(employee_id)`
3. `FOREIGN KEY (created_by) REFERENCES public.employee(employee_id)`
4. `FOREIGN KEY (requisition_id) REFERENCES purchasing.purchase_requisition(requisition_id)`
5. `FOREIGN KEY (supplier_id) REFERENCES public.supplier(supplier_id)`
6. `UNIQUE (order_id, supplier_id)`
7. `UNIQUE (po_no)`
8. `CHECK (((currency_code)::text ~ '^[A-Z]{3}$'::text))`
9. `CHECK (((status)::text = ANY ((ARRAY['DRAFT'::character varying, 'APPROVED'::character varying, 'SENT'::character varying, 'PARTIALLY_RECEIVED'::character varying, 'RECEIVED'::character varying, 'CLOSED'::character varying, 'CANCELLED'::character varying])::text[])))`
10. `CHECK ((expected_delivery_date >= order_date))`
11. `CHECK ((payment_terms_days >= 0))`

## `purchasing.purchase_order_line`

Item, quantity and agreed price on a purchase order.

| Column | PostgreSQL type | Null and default | Keys and checks | Meaning |
| --- | --- | --- | --- | --- |
| `order_line_id` | `integer` | Required, generated identity | PK 1, UQ 7 | Surrogate PO line identifier |
| `order_id` | `integer` | Required | FK 3, UQ 6 | Purchase order the line belongs to |
| `line_no` | `integer` | Required | UQ 6, CK 10 | Line number within the order |
| `requisition_line_id` | `integer` | Nullable | FK 4, FK 5 | Requisition line being fulfilled; must be for the same item |
| `item_id` | `integer` | Required | FK 2, FK 5, UQ 7 | Ordered item; must be active and purchasable |
| `ordered_quantity` | `numeric(12,3)` | Required | CK 8 | Ordered quantity |
| `unit_price` | `numeric(12,2)` | Required | CK 9 | Agreed price per unit |
| `line_total` | `numeric(22,2)` | Generated (stored) | — | Generated: ordered quantity × unit price |
| `notes` | `text` | Nullable | — | Free-text notes |

1. `PRIMARY KEY (order_line_id)`
2. `FOREIGN KEY (item_id) REFERENCES public.item(item_id)`
3. `FOREIGN KEY (order_id) REFERENCES purchasing.purchase_order(order_id) ON DELETE CASCADE`
4. `FOREIGN KEY (requisition_line_id) REFERENCES purchasing.purchase_requisition_line(requisition_line_id)`
5. `FOREIGN KEY (requisition_line_id, item_id) REFERENCES purchasing.purchase_requisition_line(requisition_line_id, item_id)`
6. `UNIQUE (order_id, line_no)`
7. `UNIQUE (order_line_id, item_id)`
8. `CHECK (((ordered_quantity > (0)::numeric) AND (ordered_quantity <> 'NaN'::numeric)))`
9. `CHECK (((unit_price >= (0)::numeric) AND (unit_price <> 'NaN'::numeric)))`
10. `CHECK ((line_no > 0))`

Rules enforced by triggers:

- `trg_guard_po_line`: The ordered item must be active and purchasable.

## `purchasing.goods_receipt`

Delivery received against a purchase order (GR header).

| Column | PostgreSQL type | Null and default | Keys and checks | Meaning |
| --- | --- | --- | --- | --- |
| `receipt_id` | `integer` | Required, generated identity | PK 1 | Surrogate receipt identifier |
| `receipt_no` | `character varying(24)` | Required | UQ 8 | Business number, e.g. `GR-2026-0001` |
| `order_id` | `integer` | Required | FK 4, FK 5 | Purchase order being received |
| `supplier_id` | `integer` | Required | FK 5, FK 7 | Delivering supplier; must be the PO's supplier |
| `location_id` | `integer` | Required | FK 3 | Store or warehouse receiving the goods |
| `delivery_note_no` | `character varying(50)` | Required | — | Supplier delivery note (irsaliye) number |
| `received_on` | `date` | Required, default `CURRENT_DATE` | — | Receipt date |
| `received_by` | `integer` | Required | FK 6 | Employee who received the goods |
| `inspected_by` | `integer` | Nullable | FK 2 | Quality-control employee |
| `status` | `character varying(15)` | Required, default `'RECEIVED'` | CK 9 | `RECEIVED`, `INSPECTED`, `POSTED` (stock posted to the ledger) or `CANCELLED` |
| `notes` | `text` | Nullable | — | Free-text notes |
| `created_at` | `timestamp with time zone` | Required, default `CURRENT_TIMESTAMP` | — | Row creation timestamp |

1. `PRIMARY KEY (receipt_id)`
2. `FOREIGN KEY (inspected_by) REFERENCES public.employee(employee_id)`
3. `FOREIGN KEY (location_id) REFERENCES inventory.stock_location(location_id)`
4. `FOREIGN KEY (order_id) REFERENCES purchasing.purchase_order(order_id)`
5. `FOREIGN KEY (order_id, supplier_id) REFERENCES purchasing.purchase_order(order_id, supplier_id)`
6. `FOREIGN KEY (received_by) REFERENCES public.employee(employee_id)`
7. `FOREIGN KEY (supplier_id) REFERENCES public.supplier(supplier_id)`
8. `UNIQUE (receipt_no)`
9. `CHECK (((status)::text = ANY ((ARRAY['RECEIVED'::character varying, 'INSPECTED'::character varying, 'POSTED'::character varying, 'CANCELLED'::character varying])::text[])))`

Rules enforced by triggers:

- `p2p_freeze_posted_receipt`: Bridge: a `POSTED` receipt cannot be changed or deleted.
- `p2p_receipt_stock_complete`: Bridge: at commit, a `POSTED` receipt must have its `P2P_RECEIPT` ledger movements (use `purchasing.post_goods_receipt`).

## `purchasing.goods_receipt_line`

Quantity received, accepted and rejected for one PO line.

| Column | PostgreSQL type | Null and default | Keys and checks | Meaning |
| --- | --- | --- | --- | --- |
| `receipt_line_id` | `integer` | Required, generated identity | PK 1, UQ 6, UQ 7 | Surrogate receipt line identifier |
| `receipt_id` | `integer` | Required | FK 4, UQ 5 | Receipt the line belongs to |
| `line_no` | `integer` | Required | UQ 5, CK 13 | Line number within the receipt |
| `order_line_id` | `integer` | Required | FK 3, UQ 7 | PO line received; must belong to the receipt's purchase order |
| `item_id` | `integer` | Required | FK 2, FK 3, UQ 6 | Received item; must equal the PO line item |
| `received_quantity` | `numeric(12,3)` | Required | CK 8, CK 10 | Quantity delivered |
| `accepted_quantity` | `numeric(12,3)` | Required | CK 8, CK 9 | Quantity accepted by inspection |
| `rejected_quantity` | `numeric(12,3)` | Required, default `0.000` | CK 8, CK 11, CK 12 | Quantity rejected; accepted + rejected = received |
| `rejection_reason` | `text` | Nullable | CK 11 | Required when any quantity is rejected |
| `notes` | `text` | Nullable | — | Free-text notes |

1. `PRIMARY KEY (receipt_line_id)`
2. `FOREIGN KEY (item_id) REFERENCES public.item(item_id)`
3. `FOREIGN KEY (order_line_id, item_id) REFERENCES purchasing.purchase_order_line(order_line_id, item_id)`
4. `FOREIGN KEY (receipt_id) REFERENCES purchasing.goods_receipt(receipt_id) ON DELETE CASCADE`
5. `UNIQUE (receipt_id, line_no)`
6. `UNIQUE (receipt_line_id, item_id)`
7. `UNIQUE (receipt_line_id, order_line_id)`
8. `CHECK (((accepted_quantity + rejected_quantity) = received_quantity))`
9. `CHECK (((accepted_quantity >= (0)::numeric) AND (accepted_quantity <> 'NaN'::numeric)))`
10. `CHECK (((received_quantity > (0)::numeric) AND (received_quantity <> 'NaN'::numeric)))`
11. `CHECK (((rejected_quantity = (0)::numeric) OR ((rejected_quantity > (0)::numeric) AND (rejection_reason IS NOT NULL))))`
12. `CHECK (((rejected_quantity >= (0)::numeric) AND (rejected_quantity <> 'NaN'::numeric)))`
13. `CHECK ((line_no > 0))`

Rules enforced by triggers:

- `p2p_guard_receipt_line_edit`: Bridge: lines of a `POSTED` receipt cannot be added, changed or deleted, and lines cannot move between receipts.
- `trg_gr_line_same_order`: The PO line must belong to the receipt header's purchase order.

## `purchasing.supplier_invoice`

Supplier bill for a purchase order.

| Column | PostgreSQL type | Null and default | Keys and checks | Meaning |
| --- | --- | --- | --- | --- |
| `invoice_id` | `integer` | Required, generated identity | PK 1 | Surrogate invoice identifier |
| `invoice_no` | `character varying(50)` | Required | UQ 6 | Supplier invoice number, unique per supplier |
| `supplier_id` | `integer` | Required | FK 3, FK 5, UQ 6 | Billing supplier; must be the PO's supplier |
| `order_id` | `integer` | Required | FK 2, FK 3 | Purchase order being billed |
| `invoice_date` | `date` | Required | CK 12 | Invoice date |
| `due_date` | `date` | Required | CK 12 | Payment due date; not before the invoice date |
| `currency_code` | `character varying(3)` | Required, default `'TRY'` | CK 7 | ISO 4217 currency code |
| `subtotal_amount` | `numeric(22,2)` | Required | CK 9, CK 13 | Net amount; must equal the sum of the line totals (checked at commit) |
| `tax_amount` | `numeric(22,2)` | Required, default `0.00` | CK 10, CK 13 | VAT amount |
| `total_amount` | `numeric(22,2)` | Required | CK 11, CK 13 | Gross amount = subtotal + tax |
| `recorded_by` | `integer` | Required | FK 4 | Accounting employee who recorded the invoice |
| `status` | `character varying(25)` | Required, default `'RECEIVED'` | CK 8 | `RECEIVED`, `MATCHED`, `APPROVED_FOR_PAYMENT`, `PARTIALLY_PAID`, `PAID`, `CANCELLED`, `DISPUTED` |
| `notes` | `text` | Nullable | — | Free-text notes |
| `created_at` | `timestamp with time zone` | Required, default `CURRENT_TIMESTAMP` | — | Row creation timestamp |

1. `PRIMARY KEY (invoice_id)`
2. `FOREIGN KEY (order_id) REFERENCES purchasing.purchase_order(order_id)`
3. `FOREIGN KEY (order_id, supplier_id) REFERENCES purchasing.purchase_order(order_id, supplier_id)`
4. `FOREIGN KEY (recorded_by) REFERENCES public.employee(employee_id)`
5. `FOREIGN KEY (supplier_id) REFERENCES public.supplier(supplier_id)`
6. `UNIQUE (supplier_id, invoice_no)`
7. `CHECK (((currency_code)::text ~ '^[A-Z]{3}$'::text))`
8. `CHECK (((status)::text = ANY ((ARRAY['RECEIVED'::character varying, 'MATCHED'::character varying, 'APPROVED_FOR_PAYMENT'::character varying, 'PARTIALLY_PAID'::character varying, 'PAID'::character varying, 'CANCELLED'::character varying, 'DISPUTED'::character varying])::text[])))`
9. `CHECK (((subtotal_amount >= (0)::numeric) AND (subtotal_amount <> 'NaN'::numeric)))`
10. `CHECK (((tax_amount >= (0)::numeric) AND (tax_amount <> 'NaN'::numeric)))`
11. `CHECK (((total_amount > (0)::numeric) AND (total_amount <> 'NaN'::numeric)))`
12. `CHECK ((due_date >= invoice_date))`
13. `CHECK ((total_amount = (subtotal_amount + tax_amount)))`

Rules enforced by triggers:

- `trg_invoice_subtotal_header`: At commit, the invoice subtotal must equal the sum of its line totals.

## `purchasing.supplier_invoice_line`

Billed quantity and price for one PO line.

| Column | PostgreSQL type | Null and default | Keys and checks | Meaning |
| --- | --- | --- | --- | --- |
| `invoice_line_id` | `integer` | Required, generated identity | PK 1, UQ 8 | Surrogate invoice line identifier |
| `invoice_id` | `integer` | Required | FK 2, UQ 7 | Invoice the line belongs to |
| `line_no` | `integer` | Required | UQ 7, CK 11 | Line number within the invoice |
| `order_line_id` | `integer` | Required | FK 4, FK 6, UQ 8 | PO line billed; must belong to the invoice's purchase order |
| `receipt_line_id` | `integer` | Nullable | FK 5, FK 6 | Receipt line billed; must be a receipt of the same PO line and item |
| `item_id` | `integer` | Required | FK 3, FK 4, FK 5 | Billed item; must equal the PO line item |
| `billed_quantity` | `numeric(12,3)` | Required | CK 9 | Quantity billed |
| `unit_price` | `numeric(12,2)` | Required | CK 10 | Billed price per unit |
| `line_total` | `numeric(22,2)` | Generated (stored) | — | Generated: billed quantity × unit price |
| `tax_rate` | `numeric(5,2)` | Required, default `20.00` | CK 12 | VAT rate in percent |
| `notes` | `text` | Nullable | — | Free-text notes |

1. `PRIMARY KEY (invoice_line_id)`
2. `FOREIGN KEY (invoice_id) REFERENCES purchasing.supplier_invoice(invoice_id) ON DELETE CASCADE`
3. `FOREIGN KEY (item_id) REFERENCES public.item(item_id)`
4. `FOREIGN KEY (order_line_id, item_id) REFERENCES purchasing.purchase_order_line(order_line_id, item_id)`
5. `FOREIGN KEY (receipt_line_id, item_id) REFERENCES purchasing.goods_receipt_line(receipt_line_id, item_id)`
6. `FOREIGN KEY (receipt_line_id, order_line_id) REFERENCES purchasing.goods_receipt_line(receipt_line_id, order_line_id)`
7. `UNIQUE (invoice_id, line_no)`
8. `UNIQUE (invoice_line_id, order_line_id)`
9. `CHECK (((billed_quantity > (0)::numeric) AND (billed_quantity <> 'NaN'::numeric)))`
10. `CHECK (((unit_price >= (0)::numeric) AND (unit_price <> 'NaN'::numeric)))`
11. `CHECK ((line_no > 0))`
12. `CHECK ((tax_rate >= (0)::numeric))`

Rules enforced by triggers:

- `trg_inv_line_same_order`: The PO line must belong to the invoice header's purchase order.
- `trg_invoice_subtotal_lines`: At commit, the invoice subtotal must equal the sum of its line totals.

## `purchasing.three_way_match`

Stored result of comparing a PO line, its receipt and its invoice.

| Column | PostgreSQL type | Null and default | Keys and checks | Meaning |
| --- | --- | --- | --- | --- |
| `match_id` | `integer` | Required, generated identity | PK 1 | Surrogate match identifier |
| `match_no` | `character varying(32)` | Required | UQ 9 | Business number of the match record |
| `invoice_line_id` | `integer` | Required | FK 2, FK 3, UQ 8 | Invoice line compared; must be for `order_line_id` |
| `receipt_line_id` | `integer` | Required | FK 6, FK 7, UQ 8 | Receipt line compared; must be for `order_line_id` |
| `order_line_id` | `integer` | Required | FK 3, FK 5, FK 7 | PO line compared |
| `matched_on` | `date` | Required, default `CURRENT_DATE` | — | Match date |
| `matched_by` | `integer` | Required | FK 4 | Employee who performed the match |
| `ordered_quantity` | `numeric(12,3)` | Required | — | Quantity on the PO line |
| `received_quantity` | `numeric(12,3)` | Required | — | Accepted quantity on the receipt line |
| `billed_quantity` | `numeric(12,3)` | Required | — | Quantity on the invoice line |
| `po_unit_price` | `numeric(12,2)` | Required | — | PO price per unit |
| `invoice_unit_price` | `numeric(12,2)` | Required | — | Invoice price per unit |
| `quantity_variance` | `numeric(12,3)` | Generated (stored) | — | Generated: billed − received |
| `price_variance` | `numeric(12,2)` | Generated (stored) | — | Generated: invoice price − PO price |
| `amount_variance` | `numeric(22,2)` | Generated (stored) | — | Generated: billed amount − received amount at PO price |
| `match_status` | `character varying(25)` | Required | CK 10 | `EXACT_MATCH`, `WITHIN_TOLERANCE`, `QUANTITY_MISMATCH`, `PRICE_MISMATCH`, `REJECTED` |
| `is_approved_for_payment` | `boolean` | Required, default `false` | — | Invoice line released for payment |
| `variance_notes` | `text` | Nullable | — | Explanation of any variance |
| `created_at` | `timestamp with time zone` | Required, default `CURRENT_TIMESTAMP` | — | Row creation timestamp |

1. `PRIMARY KEY (match_id)`
2. `FOREIGN KEY (invoice_line_id) REFERENCES purchasing.supplier_invoice_line(invoice_line_id)`
3. `FOREIGN KEY (invoice_line_id, order_line_id) REFERENCES purchasing.supplier_invoice_line(invoice_line_id, order_line_id)`
4. `FOREIGN KEY (matched_by) REFERENCES public.employee(employee_id)`
5. `FOREIGN KEY (order_line_id) REFERENCES purchasing.purchase_order_line(order_line_id)`
6. `FOREIGN KEY (receipt_line_id) REFERENCES purchasing.goods_receipt_line(receipt_line_id)`
7. `FOREIGN KEY (receipt_line_id, order_line_id) REFERENCES purchasing.goods_receipt_line(receipt_line_id, order_line_id)`
8. `UNIQUE (invoice_line_id, receipt_line_id)`
9. `UNIQUE (match_no)`
10. `CHECK (((match_status)::text = ANY ((ARRAY['EXACT_MATCH'::character varying, 'WITHIN_TOLERANCE'::character varying, 'QUANTITY_MISMATCH'::character varying, 'PRICE_MISMATCH'::character varying, 'REJECTED'::character varying])::text[])))`

## `purchasing.supplier_payment`

Payment made to a supplier.

| Column | PostgreSQL type | Null and default | Keys and checks | Meaning |
| --- | --- | --- | --- | --- |
| `payment_id` | `integer` | Required, generated identity | PK 1 | Surrogate payment identifier |
| `payment_no` | `character varying(32)` | Required | UQ 4 | Business number of the payment |
| `supplier_id` | `integer` | Required | FK 3 | Supplier paid |
| `payment_date` | `date` | Required, default `CURRENT_DATE` | — | Payment date |
| `payment_method` | `character varying(20)` | Required | CK 6 | `BANK_TRANSFER`, `EFT`, `CHECK`, `CREDIT_CARD` or `CASH` |
| `bank_reference` | `character varying(64)` | Nullable | — | Bank transaction reference |
| `currency_code` | `character varying(3)` | Required, default `'TRY'` | CK 5 | ISO 4217 currency code |
| `total_paid` | `numeric(22,2)` | Required | CK 8 | Amount paid |
| `recorded_by` | `integer` | Required | FK 2 | Accounting employee who recorded the payment |
| `status` | `character varying(12)` | Required, default `'POSTED'` | CK 7 | `DRAFT`, `POSTED` or `VOID` |
| `notes` | `text` | Nullable | — | Free-text notes |
| `created_at` | `timestamp with time zone` | Required, default `CURRENT_TIMESTAMP` | — | Row creation timestamp |

1. `PRIMARY KEY (payment_id)`
2. `FOREIGN KEY (recorded_by) REFERENCES public.employee(employee_id)`
3. `FOREIGN KEY (supplier_id) REFERENCES public.supplier(supplier_id)`
4. `UNIQUE (payment_no)`
5. `CHECK (((currency_code)::text ~ '^[A-Z]{3}$'::text))`
6. `CHECK (((payment_method)::text = ANY ((ARRAY['BANK_TRANSFER'::character varying, 'EFT'::character varying, 'CHECK'::character varying, 'CREDIT_CARD'::character varying, 'CASH'::character varying])::text[])))`
7. `CHECK (((status)::text = ANY ((ARRAY['DRAFT'::character varying, 'POSTED'::character varying, 'VOID'::character varying])::text[])))`
8. `CHECK (((total_paid > (0)::numeric) AND (total_paid <> 'NaN'::numeric)))`

## `purchasing.supplier_payment_allocation`

Part of a payment applied to one invoice.

| Column | PostgreSQL type | Null and default | Keys and checks | Meaning |
| --- | --- | --- | --- | --- |
| `allocation_id` | `integer` | Required, generated identity | PK 1 | Surrogate allocation identifier |
| `payment_id` | `integer` | Required | FK 3, UQ 4 | Payment being applied |
| `invoice_id` | `integer` | Required | FK 2, UQ 4 | Invoice being settled |
| `allocated_amount` | `numeric(22,2)` | Required | CK 5 | Amount applied; total per invoice cannot exceed the invoice total |
| `notes` | `text` | Nullable | — | Free-text notes |

1. `PRIMARY KEY (allocation_id)`
2. `FOREIGN KEY (invoice_id) REFERENCES purchasing.supplier_invoice(invoice_id)`
3. `FOREIGN KEY (payment_id) REFERENCES purchasing.supplier_payment(payment_id) ON DELETE CASCADE`
4. `UNIQUE (payment_id, invoice_id)`
5. `CHECK (((allocated_amount > (0)::numeric) AND (allocated_amount <> 'NaN'::numeric)))`

Rules enforced by triggers:

- `trg_guard_payment_allocation`: Payment date not before the invoice date; allocations per invoice cannot exceed its total. Sets the invoice to `PAID` or `PARTIALLY_PAID`.

## `purchasing.v_three_way_match_audit`

Live comparison of every invoice line with its PO line and receipt line.

| Column | PostgreSQL type | Null and default | Keys and checks | Meaning |
| --- | --- | --- | --- | --- |
| `po_no` | `character varying(24)` | Derived | — | Purchase order number |
| `supplier_name` | `character varying(150)` | Derived | — | Supplier name |
| `po_line_no` | `integer` | Derived | — | PO line number |
| `item_code` | `character varying(20)` | Derived | — | Item code |
| `item_name` | `character varying(150)` | Derived | — | Item name |
| `ordered_quantity` | `numeric(12,3)` | Derived | — | Ordered quantity |
| `po_unit_price` | `numeric(12,2)` | Derived | — | PO price per unit |
| `receipt_no` | `character varying(24)` | Derived | — | Receipt number |
| `delivery_note_no` | `character varying(50)` | Derived | — | Delivery note number |
| `received_quantity` | `numeric(12,3)` | Derived | — | Received quantity |
| `accepted_quantity` | `numeric(12,3)` | Derived | — | Accepted quantity |
| `rejected_quantity` | `numeric(12,3)` | Derived | — | Rejected quantity |
| `rejection_reason` | `text` | Derived | — | Rejection reason |
| `invoice_no` | `character varying(50)` | Derived | — | Invoice number |
| `invoice_date` | `date` | Derived | — | Invoice date |
| `billed_quantity` | `numeric(12,3)` | Derived | — | Billed quantity |
| `billed_unit_price` | `numeric(12,2)` | Derived | — | Invoice price per unit |
| `quantity_variance` | `numeric` | Derived | — | Billed − accepted quantity |
| `price_variance` | `numeric` | Derived | — | Invoice price − PO price |
| `total_variance_amount` | `numeric` | Derived | — | Billed amount − accepted amount at PO price |
| `computed_match_status` | `text` | Derived | — | `EXACT_MATCH`, `EXACT_PRICE_PARTIAL_QTY`, `OVERBILLED_QTY_MISMATCH`, `PRICE_MISMATCH` or `VARIANCE_REVIEW` |

## `purchasing.supplier_invoice_balance`

Paid amount and open balance of each supplier invoice.

| Column | PostgreSQL type | Null and default | Keys and checks | Meaning |
| --- | --- | --- | --- | --- |
| `invoice_id` | `integer` | Derived | — | Invoice identifier |
| `invoice_no` | `character varying(50)` | Derived | — | Invoice number |
| `supplier_id` | `integer` | Derived | — | Supplier identifier |
| `supplier_name` | `character varying(150)` | Derived | — | Supplier name |
| `po_no` | `character varying(24)` | Derived | — | Purchase order number |
| `invoice_date` | `date` | Derived | — | Invoice date |
| `due_date` | `date` | Derived | — | Due date |
| `currency_code` | `character varying(3)` | Derived | — | Currency |
| `subtotal_amount` | `numeric(22,2)` | Derived | — | Net amount |
| `tax_amount` | `numeric(22,2)` | Derived | — | VAT amount |
| `total_amount` | `numeric(22,2)` | Derived | — | Gross amount |
| `paid_amount` | `numeric` | Derived | — | Sum of allocations |
| `balance_due` | `numeric` | Derived | — | Total − paid |
| `payment_status` | `text` | Derived | — | `PAID`, `PARTIALLY_PAID` or `UNPAID` |

## `purchasing.v_po_fulfillment_status`

Received, rejected and billed quantities per PO line.

| Column | PostgreSQL type | Null and default | Keys and checks | Meaning |
| --- | --- | --- | --- | --- |
| `order_id` | `integer` | Derived | — | Purchase order identifier |
| `po_no` | `character varying(24)` | Derived | — | Purchase order number |
| `supplier_id` | `integer` | Derived | — | Supplier identifier |
| `supplier_name` | `character varying(150)` | Derived | — | Supplier name |
| `order_line_id` | `integer` | Derived | — | PO line identifier |
| `line_no` | `integer` | Derived | — | PO line number |
| `item_id` | `integer` | Derived | — | Item identifier |
| `item_code` | `character varying(20)` | Derived | — | Item code |
| `item_name` | `character varying(150)` | Derived | — | Item name |
| `ordered_quantity` | `numeric(12,3)` | Derived | — | Ordered quantity |
| `received_quantity` | `numeric` | Derived | — | Accepted quantity received so far |
| `rejected_quantity` | `numeric` | Derived | — | Rejected quantity so far |
| `billed_quantity` | `numeric` | Derived | — | Billed quantity so far |
| `pending_receipt_quantity` | `numeric` | Derived | — | Ordered − accepted |
| `fulfillment_status` | `text` | Derived | — | `FULLY_RECEIVED`, `PARTIALLY_RECEIVED` or `PENDING` |
