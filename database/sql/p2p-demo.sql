-- ============================================================================
-- MISY4901 Retail ERP: P2P (Procure-to-Pay) live demo
-- ----------------------------------------------------------------------------
-- One purchase walked end to end:
--   Requisition -> Purchase Order -> Goods Receipt (+ stock posting)
--   -> Supplier Invoice -> Three-Way Match -> Supplier Payment
--
-- Scenario: Production (URT) needs 40 L of water-based matte varnish (SM-0002).
-- The buyer orders it from Marmara Boya (T-0004) at 195.00 TRY/L. 40 L arrive,
-- quality control rejects 2 L (dented cans), and 38 L go into the central warehouse.
-- The supplier bills the 38 accepted litres; accounting matches and pays the bill.
--
-- Run with psql (or pgAdmin > Tools > PSQL Tool) on a database built by
-- full-integration-test.sql:
--     psql -d erp_test -f database/sql/p2p-demo.sql
-- Everything runs inside one transaction that is ROLLED BACK at the end, so the
-- demo can be repeated. Change the last line to COMMIT to keep the documents.
-- ============================================================================
\set ON_ERROR_STOP on
\set QUIET on
\pset pager off
\pset footer off

BEGIN;

-- Actors and master data (resolved by business code, never by hard-coded id)
SELECT (SELECT employee_id   FROM public.employee   WHERE employee_no = 'E-0003') AS requester,      -- Production chief
       (SELECT employee_id   FROM public.employee   WHERE employee_no = 'E-0001') AS approver,       -- General manager
       (SELECT employee_id   FROM public.employee   WHERE employee_no = 'E-0004') AS buyer,          -- Purchasing specialist
       (SELECT employee_id   FROM public.employee   WHERE employee_no = 'E-0007') AS inspector,      -- Quality control
       (SELECT employee_id   FROM public.employee   WHERE employee_no = 'E-0006') AS accountant,     -- Accounting
       (SELECT department_id FROM public.department WHERE department_code = 'URT') AS dept,
       (SELECT supplier_id   FROM public.supplier   WHERE supplier_code = 'T-0004') AS supplier,
       (SELECT item_id       FROM public.item       WHERE item_code = 'SM-0002') AS item,
       (SELECT location_id   FROM inventory.stock_location WHERE location_code = 'WH-CENTRAL') AS warehouse
\gset

\echo
\echo '=== Stock of varnish in the central warehouse BEFORE the purchase ==='
SELECT i.item_code, i.item_name, COALESCE(b.quantity_on_hand, 0) AS on_hand
FROM public.item i
LEFT JOIN inventory.stock_balance b ON b.item_id = i.item_id AND b.location_id = :warehouse
WHERE i.item_id = :item;

-- ---------------------------------------------------------------------------
\echo
\echo '=== STEP 1. Purchase Requisition: Production asks for 40 L of varnish ==='
INSERT INTO purchasing.purchase_requisition
    (requisition_no, department_id, requested_by, requisition_date, required_by_date, priority, status, approved_by, approved_at, justification)
VALUES ('PR-DEMO-0001', :dept, :requester, DATE '2026-12-01', DATE '2026-12-10', 'HIGH',
        'APPROVED', :approver, TIMESTAMPTZ '2026-12-01 10:00:00+03', 'Finishing line needs varnish for the December table batch')
RETURNING requisition_id AS pr_id \gset

INSERT INTO purchasing.purchase_requisition_line (requisition_id, line_no, item_id, quantity, estimated_unit_cost, notes)
VALUES (:pr_id, 1, :item, 40, 200.00, 'Water-based matte varnish')
RETURNING requisition_line_id AS prl_id \gset

SELECT r.requisition_no, d.department_name AS department, e.first_name || ' ' || e.last_name AS requested_by,
       r.priority, r.status, l.quantity, l.estimated_unit_cost, l.line_total AS estimated_total
FROM purchasing.purchase_requisition r
JOIN purchasing.purchase_requisition_line l USING (requisition_id)
JOIN public.department d USING (department_id)
JOIN public.employee e ON e.employee_id = r.requested_by
WHERE r.requisition_id = :pr_id;

-- ---------------------------------------------------------------------------
\echo
\echo '=== STEP 2. Purchase Order: the buyer converts the requisition into a PO ==='
INSERT INTO purchasing.purchase_order
    (po_no, requisition_id, supplier_id, order_date, expected_delivery_date, payment_terms_days, created_by, approved_by, status, shipping_address)
VALUES ('PO-DEMO-0001', :pr_id, :supplier, DATE '2026-12-02', DATE '2026-12-08', 60, :buyer, :approver, 'SENT', 'Merkez Lojistik Deposu')
RETURNING order_id AS po_id \gset

-- the PO line copies item and quantity from the requisition line it fulfils
INSERT INTO purchasing.purchase_order_line (order_id, line_no, requisition_line_id, item_id, ordered_quantity, unit_price)
SELECT :po_id, 1, requisition_line_id, item_id, quantity, 195.00
FROM purchasing.purchase_requisition_line WHERE requisition_line_id = :prl_id
RETURNING order_line_id AS pol_id \gset

UPDATE purchasing.purchase_requisition SET status = 'CLOSED' WHERE requisition_id = :pr_id;

SELECT po.po_no, r.requisition_no AS from_requisition, s.supplier_name, po.status,
       pol.ordered_quantity, pol.unit_price, pol.line_total AS order_total
FROM purchasing.purchase_order po
JOIN purchasing.purchase_order_line pol USING (order_id)
JOIN purchasing.purchase_requisition r USING (requisition_id)
JOIN public.supplier s USING (supplier_id)
WHERE po.order_id = :po_id;

-- ---------------------------------------------------------------------------
\echo
\echo '=== STEP 3. Goods Receipt: 40 L delivered, QC accepts 38 L and rejects 2 L ==='
INSERT INTO purchasing.goods_receipt
    (receipt_no, order_id, supplier_id, location_id, delivery_note_no, received_on, received_by, inspected_by, status)
VALUES ('GR-DEMO-0001', :po_id, :supplier, :warehouse, 'IRS-MRM-DEMO-01', DATE '2026-12-08', :inspector, :inspector, 'INSPECTED')
RETURNING receipt_id AS gr_id \gset

INSERT INTO purchasing.goods_receipt_line
    (receipt_id, line_no, order_line_id, item_id, received_quantity, accepted_quantity, rejected_quantity, rejection_reason)
VALUES (:gr_id, 1, :pol_id, :item, 40, 38, 2, 'Two cans dented and leaking')
RETURNING receipt_line_id AS grl_id \gset

\echo 'Posting the receipt writes the accepted quantity to the shared inventory ledger (movements created):'
SELECT purchasing.post_goods_receipt(:gr_id) AS stock_movements_posted;
UPDATE purchasing.purchase_order SET status = 'PARTIALLY_RECEIVED' WHERE order_id = :po_id;

SELECT gr.receipt_no, gr.delivery_note_no, gr.status, l.received_quantity, l.accepted_quantity,
       l.rejected_quantity, l.rejection_reason
FROM purchasing.goods_receipt gr JOIN purchasing.goods_receipt_line l USING (receipt_id)
WHERE gr.receipt_id = :gr_id;

-- ---------------------------------------------------------------------------
\echo
\echo '=== STEP 4. Supplier Invoice: Marmara Boya bills the 38 accepted litres ==='
-- subtotal 38 x 195.00 = 7,410.00 ; VAT 20% = 1,482.00 ; total 8,892.00 TRY
INSERT INTO purchasing.supplier_invoice
    (invoice_no, supplier_id, order_id, invoice_date, due_date, subtotal_amount, tax_amount, total_amount, recorded_by)
VALUES ('FAT-MRM-DEMO-0001', :supplier, :po_id, DATE '2026-12-09', DATE '2027-02-07', 7410.00, 1482.00, 8892.00, :accountant)
RETURNING invoice_id AS inv_id \gset

INSERT INTO purchasing.supplier_invoice_line
    (invoice_id, line_no, order_line_id, receipt_line_id, item_id, billed_quantity, unit_price, tax_rate)
VALUES (:inv_id, 1, :pol_id, :grl_id, :item, 38, 195.00, 20.00)
RETURNING invoice_line_id AS invl_id \gset

SELECT invoice_no, invoice_date, due_date, subtotal_amount, tax_amount, total_amount, status
FROM purchasing.supplier_invoice WHERE invoice_id = :inv_id;

-- ---------------------------------------------------------------------------
\echo
\echo '=== STEP 5. Three-Way Match: PO line vs. goods receipt vs. invoice ==='
SELECT po_no, item_code, ordered_quantity, po_unit_price,
       accepted_quantity, rejected_quantity,
       billed_quantity, billed_unit_price,
       quantity_variance, price_variance, total_variance_amount, computed_match_status
FROM purchasing.v_three_way_match_audit
WHERE invoice_no = 'FAT-MRM-DEMO-0001';

-- record the match result and release the invoice for payment
INSERT INTO purchasing.three_way_match
    (match_no, invoice_line_id, receipt_line_id, order_line_id, matched_on, matched_by,
     ordered_quantity, received_quantity, billed_quantity, po_unit_price, invoice_unit_price,
     match_status, is_approved_for_payment, variance_notes)
SELECT '3WM-DEMO-0001', il.invoice_line_id, gl.receipt_line_id, pl.order_line_id, DATE '2026-12-09', :accountant,
       pl.ordered_quantity, gl.accepted_quantity, il.billed_quantity, pl.unit_price, il.unit_price,
       CASE WHEN il.billed_quantity = gl.accepted_quantity AND il.unit_price = pl.unit_price
            THEN 'EXACT_MATCH' ELSE 'QUANTITY_MISMATCH' END,
       il.billed_quantity = gl.accepted_quantity AND il.unit_price = pl.unit_price,
       'Billed quantity equals accepted quantity; rejected 2 L not billed'
FROM purchasing.supplier_invoice_line il
JOIN purchasing.goods_receipt_line gl ON gl.receipt_line_id = il.receipt_line_id
JOIN purchasing.purchase_order_line pl ON pl.order_line_id = il.order_line_id
WHERE il.invoice_line_id = :invl_id;

UPDATE purchasing.supplier_invoice SET status = 'APPROVED_FOR_PAYMENT' WHERE invoice_id = :inv_id;

SELECT match_no, match_status, quantity_variance, price_variance, amount_variance, is_approved_for_payment
FROM purchasing.three_way_match WHERE match_no = '3WM-DEMO-0001';

-- ---------------------------------------------------------------------------
\echo
\echo '=== STEP 6. Supplier Payment: accounting pays the approved invoice by EFT ==='
INSERT INTO purchasing.supplier_payment
    (payment_no, supplier_id, payment_date, payment_method, bank_reference, total_paid, recorded_by)
VALUES ('PAY-DEMO-0001', :supplier, DATE '2026-12-15', 'EFT', 'EFT-DEMO-20261215', 8892.00, :accountant)
RETURNING payment_id AS pay_id \gset

INSERT INTO purchasing.supplier_payment_allocation (payment_id, invoice_id, allocated_amount)
VALUES (:pay_id, :inv_id, 8892.00);

-- ---------------------------------------------------------------------------
\echo
\echo '=== RESULT. Invoice balance, PO fulfilment and stock after the cycle ==='
SELECT invoice_no, total_amount, paid_amount, balance_due, payment_status
FROM purchasing.supplier_invoice_balance WHERE invoice_id = :inv_id;

SELECT po_no, item_code, ordered_quantity, received_quantity, rejected_quantity, billed_quantity,
       pending_receipt_quantity, fulfillment_status
FROM purchasing.v_po_fulfillment_status WHERE order_id = :po_id;

SELECT i.item_code, i.item_name, b.quantity_on_hand AS on_hand_after
FROM inventory.stock_balance b JOIN public.item i USING (item_id)
WHERE b.item_id = :item AND b.location_id = :warehouse;

\echo
\echo '=== The document chain, joined through its foreign keys ==='
SELECT r.requisition_no, po.po_no, gr.receipt_no, inv.invoice_no, m.match_no, p.payment_no,
       e.first_name || ' ' || e.last_name AS requested_by, s.supplier_name, i.item_code
FROM purchasing.purchase_requisition r
JOIN purchasing.purchase_requisition_line rl ON rl.requisition_id = r.requisition_id
JOIN purchasing.purchase_order_line pl ON pl.requisition_line_id = rl.requisition_line_id
JOIN purchasing.purchase_order po ON po.order_id = pl.order_id
JOIN purchasing.goods_receipt_line gl ON gl.order_line_id = pl.order_line_id
JOIN purchasing.goods_receipt gr ON gr.receipt_id = gl.receipt_id
JOIN purchasing.supplier_invoice_line il ON il.receipt_line_id = gl.receipt_line_id
JOIN purchasing.supplier_invoice inv ON inv.invoice_id = il.invoice_id
JOIN purchasing.three_way_match m ON m.invoice_line_id = il.invoice_line_id
JOIN purchasing.supplier_payment_allocation a ON a.invoice_id = inv.invoice_id
JOIN purchasing.supplier_payment p ON p.payment_id = a.payment_id
JOIN public.employee e ON e.employee_id = r.requested_by
JOIN public.supplier s ON s.supplier_id = po.supplier_id
JOIN public.item i ON i.item_id = pl.item_id
WHERE r.requisition_id = :pr_id;

ROLLBACK;  -- change to COMMIT to keep the demo documents
