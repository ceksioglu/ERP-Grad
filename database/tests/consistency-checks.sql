-- Checks that running totals match their documents, and that every stock movement has the right document.
-- Reads the data that is already there. Lists every problem it finds.

CREATE TEMP TABLE problem (what TEXT, id INTEGER, stored NUMERIC, actual NUMERIC);

-- Records that were reversed, and the reversals themselves, don't count.
CREATE TEMP VIEW live_movement AS
SELECT * FROM inventory.stock_movement m
WHERE reverses_movement_id IS NULL
  AND NOT EXISTS (SELECT 1 FROM inventory.stock_movement r WHERE r.reverses_movement_id = m.movement_id);

CREATE TEMP VIEW live_customer_payment AS
SELECT * FROM sales.customer_payment p
WHERE reverses_payment_id IS NULL
  AND NOT EXISTS (SELECT 1 FROM sales.customer_payment r WHERE r.reverses_payment_id = p.payment_id);

CREATE TEMP VIEW live_credit_note AS
SELECT * FROM sales.credit_note c
WHERE reverses_credit_note_id IS NULL
  AND NOT EXISTS (SELECT 1 FROM sales.credit_note r WHERE r.reverses_credit_note_id = c.credit_note_id);

CREATE TEMP VIEW live_supplier_allocation AS
SELECT a.*, p.payment_type FROM purchasing.supplier_payment_allocation a JOIN purchasing.supplier_payment p USING (payment_id)
WHERE p.reverses_payment_id IS NULL
  AND NOT EXISTS (SELECT 1 FROM purchasing.supplier_payment r WHERE r.reverses_payment_id = p.payment_id);

CREATE TEMP VIEW live_supplier_credit_note AS
SELECT * FROM purchasing.supplier_credit_note c
WHERE reverses_credit_note_id IS NULL
  AND NOT EXISTS (SELECT 1 FROM purchasing.supplier_credit_note r WHERE r.reverses_credit_note_id = c.credit_note_id);

-- Every document with a stock movement, and the movement type it should have.
CREATE TEMP VIEW document AS
SELECT movement_id, ARRAY['SALE_ISSUE'] AS types FROM sales.shipment
UNION ALL SELECT movement_id, ARRAY['SALE_RETURN'] FROM sales.sales_return
UNION ALL SELECT movement_id, ARRAY['PROD_ISSUE', 'PROD_RETURN'] FROM production.material_movement
UNION ALL SELECT movement_id, ARRAY['PROD_RECEIPT'] FROM production.production_receipt
UNION ALL SELECT movement_id, ARRAY['RECEIPT'] FROM purchasing.goods_receipt_line WHERE movement_id IS NOT NULL
UNION ALL SELECT movement_id, ARRAY['PURCHASE_RETURN'] FROM purchasing.purchase_return
UNION ALL SELECT out_movement_id, ARRAY['TRANSFER_OUT'] FROM inventory.stock_transfer
UNION ALL SELECT in_movement_id, ARRAY['TRANSFER_IN'] FROM inventory.stock_transfer;

INSERT INTO problem
-- Stock
SELECT 'Stock balance differs from the ledger, item', item_id, b.quantity_on_hand, SUM(m.quantity * t.direction)
FROM inventory.stock_balance b JOIN inventory.stock_movement m USING (location_id, item_id) JOIN inventory.movement_type t USING (movement_type)
GROUP BY location_id, item_id, b.quantity_on_hand HAVING b.quantity_on_hand <> SUM(m.quantity * t.direction)
UNION ALL
SELECT DISTINCT 'Stock was negative on an earlier date, item', item_id, 0, balance FROM (
    SELECT item_id, SUM(SUM(quantity * movement_type.direction)) OVER (PARTITION BY location_id, item_id ORDER BY moved_on) AS balance
    FROM inventory.stock_movement JOIN inventory.movement_type USING (movement_type) GROUP BY location_id, item_id, moved_on) d
WHERE balance < 0
UNION ALL
SELECT 'Movement without one matching document', m.movement_id, 1, COUNT(d.movement_id)
FROM inventory.stock_movement m LEFT JOIN document d ON d.movement_id = m.movement_id AND m.movement_type = ANY (d.types)
WHERE m.movement_type NOT IN ('ADJUSTMENT_IN', 'ADJUSTMENT_OUT', 'REVERSAL_IN', 'REVERSAL_OUT')
GROUP BY m.movement_id HAVING COUNT(d.movement_id) <> 1

UNION ALL
SELECT 'Reversal in the wrong direction, or of another reversal', r.movement_id, NULL, NULL
FROM inventory.stock_movement r JOIN inventory.movement_type rt USING (movement_type)
JOIN inventory.stock_movement m ON m.movement_id = r.reverses_movement_id JOIN inventory.movement_type mt ON mt.movement_type = m.movement_type
WHERE rt.direction = mt.direction OR m.reverses_movement_id IS NOT NULL
UNION ALL
-- Items counted in whole units move and are required in whole units (CORE-6, MFG-15). A BOM may still use part of one.
SELECT 'Part of a whole unit moved, movement', m.movement_id, m.quantity, TRUNC(m.quantity)
FROM inventory.stock_movement m JOIN core.item i USING (item_id) JOIN core.unit_of_measure u USING (unit_code)
WHERE NOT u.allows_fractions AND m.quantity <> TRUNC(m.quantity)
UNION ALL
SELECT 'Part of a whole unit required, production component', c.production_order_component_id, c.required_quantity, CEIL(c.required_quantity)
FROM production.production_order_component c JOIN core.item i ON i.item_id = c.component_item_id JOIN core.unit_of_measure u USING (unit_code)
WHERE NOT u.allows_fractions AND c.required_quantity <> TRUNC(c.required_quantity)

-- Employees
UNION ALL
SELECT 'Assignment outside the employment period', assignment_id, NULL, NULL
FROM hr.assignment a JOIN hr.employment e USING (employment_id)
WHERE a.starts_on < e.hired_on OR COALESCE(a.ends_on, 'infinity') > COALESCE(e.left_on, 'infinity')

UNION ALL
SELECT 'Employee is active but their employment is not, or the reverse', employee_id, NULL, NULL
FROM core.employee e JOIN hr.employment USING (employee_id)
GROUP BY employee_id, e.is_active HAVING e.is_active <> bool_or(status = 'ACTIVE')

-- Sales
UNION ALL
-- A plan line counts what it planned, until its plan closes: then only what its production orders received (MFG-8).
SELECT 'Sales line planned quantity', order_line_id, planned_quantity, actual FROM (
    SELECT l.*, (SELECT COALESCE(SUM(CASE WHEN p.status = 'CLOSED'
                                          THEN (SELECT COALESCE(SUM(o.received_quantity), 0) FROM production.production_order o
                                                WHERE o.production_plan_line_id = pl.production_plan_line_id)
                                          ELSE pl.planned_quantity END), 0)
                 FROM planning.production_plan_line pl JOIN planning.production_plan p USING (production_plan_id)
                 WHERE pl.sales_order_line_id = l.order_line_id) AS actual
    FROM sales.sales_order_line l) x WHERE planned_quantity <> actual
UNION ALL
SELECT 'Sales line shipped quantity', order_line_id, shipped_quantity, actual FROM (
    SELECT l.*, (SELECT COALESCE(SUM(quantity), 0) FROM sales.shipment s WHERE order_line_id = l.order_line_id
                 AND movement_id IN (SELECT movement_id FROM live_movement)) AS actual
    FROM sales.sales_order_line l) x WHERE shipped_quantity <> actual
UNION ALL
SELECT 'Sales line returned quantity', order_line_id, returned_quantity, actual FROM (
    SELECT l.*, (SELECT COALESCE(SUM(quantity), 0) FROM sales.sales_return WHERE order_line_id = l.order_line_id
                 AND movement_id IN (SELECT movement_id FROM live_movement)) AS actual
    FROM sales.sales_order_line l) x WHERE returned_quantity <> actual
UNION ALL
SELECT 'Customer invoice total', i.invoice_id, i.total_amount, COALESCE(SUM(ROUND(quantity * unit_price, 2) + ROUND(ROUND(quantity * unit_price, 2) * tax_rate / 100, 2)), 0)
FROM sales.customer_invoice i LEFT JOIN sales.customer_invoice_line USING (invoice_id)
GROUP BY i.invoice_id HAVING i.total_amount <> COALESCE(SUM(ROUND(quantity * unit_price, 2) + ROUND(ROUND(quantity * unit_price, 2) * tax_rate / 100, 2)), 0)
UNION ALL
SELECT 'Sales line invoiced quantity', order_line_id, invoiced_quantity, actual FROM (
    SELECT l.*, (SELECT COALESCE(SUM(quantity), 0) FROM sales.customer_invoice_line JOIN sales.customer_invoice USING (invoice_id)
                 WHERE order_line_id = l.order_line_id AND status <> 'CANCELLED') AS actual
    FROM sales.sales_order_line l) x WHERE invoiced_quantity <> actual
UNION ALL
SELECT 'Customer invoice paid, credited or refunded amount', invoice_id, paid_amount + credited_amount + refunded_amount, paid + credited + refunded FROM (
    SELECT i.*, (SELECT COALESCE(SUM(amount), 0) FROM live_customer_payment WHERE invoice_id = i.invoice_id AND payment_type = 'PAYMENT') AS paid,
           (SELECT COALESCE(SUM(subtotal_amount + tax_amount), 0) FROM live_credit_note WHERE invoice_id = i.invoice_id) AS credited,
           (SELECT COALESCE(SUM(amount), 0) FROM live_customer_payment WHERE invoice_id = i.invoice_id AND payment_type = 'REFUND') AS refunded
    FROM sales.customer_invoice i) x WHERE (paid_amount, credited_amount, refunded_amount) <> (paid, credited, refunded)

-- Manufacturing
UNION ALL
SELECT 'Plan line assigned quantity', production_plan_line_id, assigned_quantity, actual FROM (
    SELECT l.*, (SELECT COALESCE(SUM(CASE WHEN status = 'COMPLETED' THEN received_quantity ELSE planned_quantity END), 0)
                 FROM production.production_order
                 WHERE production_plan_line_id = l.production_plan_line_id AND status <> 'CANCELLED') AS actual
    FROM planning.production_plan_line l) x WHERE assigned_quantity <> actual
UNION ALL
SELECT 'Production order received quantity', production_order_id, received_quantity, actual FROM (
    SELECT o.*, (SELECT COALESCE(SUM(quantity), 0) FROM production.production_receipt WHERE production_order_id = o.production_order_id
                 AND movement_id IN (SELECT movement_id FROM live_movement)) AS actual
    FROM production.production_order o) x WHERE received_quantity <> actual
UNION ALL
SELECT 'Production component issued quantity', production_order_component_id, issued_quantity, actual FROM (
    SELECT c.*, (SELECT COALESCE(SUM(-m.quantity * t.direction), 0)
                 FROM production.material_movement d JOIN live_movement m USING (movement_id) JOIN inventory.movement_type t ON t.movement_type = m.movement_type
                 WHERE d.production_order_id = c.production_order_id AND d.component_item_id = c.component_item_id) AS actual
    FROM production.production_order_component c) x WHERE issued_quantity <> actual
UNION ALL
SELECT 'More serial numbers than units received, order', production_order_id, o.received_quantity, COUNT(*)
FROM production.item_unit JOIN production.production_order o USING (production_order_id)
GROUP BY production_order_id, o.received_quantity HAVING COUNT(*) > o.received_quantity

UNION ALL
SELECT 'More serial numbers than units shipped, shipment', shipment_id, s.quantity, COUNT(*)
FROM production.item_unit JOIN sales.shipment s USING (shipment_id)
GROUP BY shipment_id, s.quantity HAVING COUNT(*) > s.quantity
UNION ALL
SELECT 'Serial numbers of a customer return (INV-9), return', return_id, quantity, units FROM (
    SELECT r.return_id, r.quantity, (SELECT COUNT(*) FROM production.item_unit_return u WHERE u.return_id = r.return_id) AS units
    FROM sales.sales_return r JOIN core.item i ON i.item_id = r.item_id AND i.is_serialized) x WHERE quantity <> units
UNION ALL
SELECT 'Serial numbers at a location (INV-9), item', item_id, on_hand, units FROM (
    SELECT i.item_id, COALESCE(b.quantity_on_hand, 0) AS on_hand,
           (SELECT COUNT(*) FROM production.item_unit u WHERE u.item_id = i.item_id AND u.location_id = l.location_id) AS units
    FROM core.item i CROSS JOIN inventory.stock_location l
    LEFT JOIN inventory.stock_balance b ON b.item_id = i.item_id AND b.location_id = l.location_id
    WHERE i.is_serialized) x WHERE on_hand <> units

-- Purchasing. A return that will be replaced lowers the received quantity.
UNION ALL
SELECT 'Purchase line received quantity', order_line_id, received_quantity, accepted FROM (
    SELECT l.*, (SELECT COALESCE(SUM(accepted_quantity), 0) FROM purchasing.goods_receipt_line WHERE order_line_id = l.order_line_id
                 AND movement_id IN (SELECT movement_id FROM live_movement)) AS accepted,
           (SELECT COALESCE(SUM(returned_quantity), 0) FROM purchasing.goods_receipt_line WHERE order_line_id = l.order_line_id) AS returned
    FROM purchasing.purchase_order_line l) x WHERE received_quantity NOT BETWEEN accepted - returned AND accepted
UNION ALL
SELECT 'Receipt line billed quantity', receipt_line_id, billed_quantity, actual FROM (
    SELECT l.*, (SELECT COALESCE(SUM(quantity), 0) FROM purchasing.supplier_invoice_line JOIN purchasing.supplier_invoice USING (invoice_id)
                 WHERE receipt_line_id = l.receipt_line_id AND status <> 'CANCELLED') AS actual
    FROM purchasing.goods_receipt_line l) x WHERE billed_quantity <> actual
UNION ALL
SELECT 'Receipt line returned quantity', receipt_line_id, returned_quantity, actual FROM (
    SELECT l.*, (SELECT COALESCE(SUM(quantity), 0) FROM purchasing.purchase_return WHERE receipt_line_id = l.receipt_line_id
                 AND movement_id IN (SELECT movement_id FROM live_movement)) AS actual
    FROM purchasing.goods_receipt_line l) x WHERE returned_quantity <> actual
UNION ALL
SELECT 'Supplier invoice total', i.invoice_id, i.total_amount,
       SUM(ROUND(quantity * unit_price, 2) + ROUND(ROUND(quantity * unit_price, 2) * tax_rate / 100, 2))
FROM purchasing.supplier_invoice i JOIN purchasing.supplier_invoice_line USING (invoice_id)
GROUP BY i.invoice_id HAVING i.total_amount <> SUM(ROUND(quantity * unit_price, 2) + ROUND(ROUND(quantity * unit_price, 2) * tax_rate / 100, 2))
UNION ALL
SELECT 'Supplier invoice paid, credited or refunded amount', invoice_id, paid_amount + credited_amount + refunded_amount, paid + credited + refunded FROM (
    SELECT i.*, (SELECT COALESCE(SUM(amount), 0) FROM live_supplier_allocation WHERE invoice_id = i.invoice_id AND payment_type = 'PAYMENT') AS paid,
           (SELECT COALESCE(SUM(subtotal_amount + tax_amount), 0) FROM live_supplier_credit_note WHERE invoice_id = i.invoice_id) AS credited,
           (SELECT COALESCE(SUM(amount), 0) FROM live_supplier_allocation WHERE invoice_id = i.invoice_id AND payment_type = 'REFUND') AS refunded
    FROM purchasing.supplier_invoice i) x WHERE (paid_amount, credited_amount, refunded_amount) <> (paid, credited, refunded)
UNION ALL
SELECT 'Supplier payment allocated amount', payment_id, allocated_amount, actual FROM (
    SELECT p.*, (SELECT COALESCE(SUM(amount), 0) FROM purchasing.supplier_payment_allocation WHERE payment_id = p.payment_id) AS actual
    FROM purchasing.supplier_payment p) x WHERE allocated_amount <> actual;

DO $$
DECLARE
    problems TEXT;
BEGIN
    SELECT string_agg(concat(what, ' ', id, ': stored ' || stored || ', actual ' || actual), E'\n') INTO problems FROM problem;
    IF problems IS NOT NULL THEN
        RAISE EXCEPTION E'Inconsistent data:\n%', problems;
    END IF;
    RAISE NOTICE 'Consistency checks passed';
END;
$$;

DROP TABLE problem;
DROP VIEW document, live_movement, live_customer_payment, live_credit_note, live_supplier_allocation, live_supplier_credit_note;
