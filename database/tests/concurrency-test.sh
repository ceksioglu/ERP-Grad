#!/usr/bin/env bash
# Has 20 people do the same thing at the same moment, and checks that limits still hold.
# Creates its own database and drops it afterwards. Uses the usual PGHOST, PGUSER, ... settings.
set -euo pipefail
cd "$(dirname "$0")"

db="erp_concurrency_test_$$"
createdb "$db"
trap 'dropdb "$db"' EXIT
psql -X -q -d "$db" -f ../install.sql > /dev/null
failed=0

# run <description> <expected successes> <SQL, with :n as the client number>
run() {
    local pids=() ok=0
    for n in $(seq 20); do
        psql -X -q -v ON_ERROR_STOP=1 -v n="$n" -d "$db" > /dev/null 2>&1 <<< "BEGIN; $3 SELECT pg_sleep(0.05); COMMIT;" &
        pids+=($!)
    done
    for pid in "${pids[@]}"; do wait "$pid" && ok=$((ok + 1)) || true; done
    echo "$1: $ok of 20 accepted, expected $2"
    [ "$ok" -eq "$2" ] || failed=1
}

psql -X -q -v ON_ERROR_STOP=1 -d "$db" <<'SQL'
INSERT INTO sales.sales_order (order_no, customer_id, ordered_on, currency_code, status, created_by) VALUES ('RACE', 1, '2026-11-01', 'TRY', 'CONFIRMED', 1);
INSERT INTO sales.sales_order_line (order_id, line_no, item_id, quantity, unit_price, tax_rate)
SELECT order_id, 1, item_id, 1000, 1, 0 FROM sales.sales_order, core.item WHERE order_no = 'RACE' AND item_code = 'BL-0001';
INSERT INTO sales.sales_order_line (order_id, line_no, item_id, quantity, unit_price, tax_rate, shipped_quantity, invoiced_quantity)
SELECT order_id, 2, item_id, 1, 1000, 0, 1, 1 FROM sales.sales_order, core.item WHERE order_no = 'RACE' AND item_code = 'HM-0002';
WITH m AS (INSERT INTO inventory.stock_movement (movement_type, location_id, item_id, quantity, moved_on, recorded_by)
    SELECT 'SALE_ISSUE', location_id, item_id, 1, '2026-12-01', 1 FROM inventory.stock_location, core.item
    WHERE location_code = 'DEPO-ANA' AND item_code = 'HM-0002' RETURNING *)
INSERT INTO sales.shipment (order_line_id, item_id, location_id, quantity, movement_id)
SELECT order_line_id, m.item_id, location_id, m.quantity, movement_id
FROM m, sales.sales_order_line JOIN sales.sales_order USING (order_id) WHERE order_no = 'RACE' AND line_no = 2;
INSERT INTO sales.customer_invoice (invoice_no, order_id, issued_on, due_on, subtotal_amount, tax_amount, issued_by)
SELECT 'RACE', order_id, '2026-12-01', '2026-12-01', 1000, 0, 1 FROM sales.sales_order WHERE order_no = 'RACE';
INSERT INTO sales.customer_invoice_line (invoice_id, line_no, order_id, order_line_id, item_id, quantity, unit_price, tax_rate)
SELECT invoice_id, 1, order_id, order_line_id, item_id, 1, 1000, 0 FROM sales.customer_invoice JOIN sales.sales_order_line USING (order_id)
WHERE invoice_no = 'RACE' AND line_no = 2;
INSERT INTO inventory.stock_movement (movement_type, location_id, item_id, quantity, moved_on, recorded_by, reason)
SELECT 'ADJUSTMENT_IN', location_id, item_id, 10, '2026-11-01', 1, 'Test' FROM inventory.stock_location, core.item
WHERE location_code = 'STORE-ANK-01' AND item_code = 'BL-0001';
SQL

run "Ship 1 each, 10 in stock" 10 "
    WITH m AS (INSERT INTO inventory.stock_movement (movement_type, location_id, item_id, quantity, moved_on, recorded_by)
        SELECT 'SALE_ISSUE', location_id, item_id, 1, '2026-11-02', 1 FROM inventory.stock_location, core.item
        WHERE location_code = 'STORE-ANK-01' AND item_code = 'BL-0001' RETURNING *)
    INSERT INTO sales.shipment (order_line_id, item_id, location_id, quantity, movement_id)
    SELECT order_line_id, m.item_id, location_id, m.quantity, movement_id
    FROM m, sales.sales_order_line JOIN sales.sales_order USING (order_id) WHERE order_no = 'RACE' AND line_no = 1;
    UPDATE sales.sales_order_line SET shipped_quantity = shipped_quantity + 1 WHERE line_no = 1 AND order_id = (SELECT order_id FROM sales.sales_order WHERE order_no = 'RACE');"

run "Customer pays 100 each on a 1000 invoice" 10 "
    INSERT INTO sales.customer_payment (payment_no, invoice_id, paid_on, amount, recorded_by)
    SELECT 'RACE-' || :n, invoice_id, '2026-11-02', 100, 1 FROM sales.customer_invoice WHERE invoice_no = 'RACE';
    UPDATE sales.customer_invoice SET paid_amount = paid_amount + 100 WHERE invoice_no = 'RACE';"

run "Pay a supplier 1000 each on an 8004 invoice" 8 "
    WITH p AS (INSERT INTO purchasing.supplier_payment (payment_no, supplier_id, paid_on, payment_method, currency_code, amount, allocated_amount, recorded_by)
        SELECT 'RACE-' || :n, supplier_id, '2026-12-01', 'EFT', 'TRY', 1000, 1000, 1 FROM purchasing.supplier_invoice WHERE invoice_no = 'FAT-BRS-2026-0501' RETURNING *)
    INSERT INTO purchasing.supplier_payment_allocation (payment_id, invoice_id, supplier_id, currency_code, amount)
    SELECT payment_id, invoice_id, p.supplier_id, 'TRY', 1000 FROM p, purchasing.supplier_invoice WHERE invoice_no = 'FAT-BRS-2026-0501';
    UPDATE purchasing.supplier_invoice SET paid_amount = paid_amount + 1000 WHERE invoice_no = 'FAT-BRS-2026-0501';"

run "Receive 4 seats each from an order of 40" 10 "
    WITH m AS (INSERT INTO inventory.stock_movement (movement_type, location_id, item_id, quantity, moved_on, recorded_by)
        SELECT 'PROD_RECEIPT', location_id, item_id, 4, '2026-11-20', 1 FROM inventory.stock_location, production.production_order
        WHERE location_code = 'DEPO-ANA' AND order_no = 'UE-2026-0003' RETURNING *)
    INSERT INTO production.production_receipt (production_order_id, item_id, location_id, quantity, movement_id)
    SELECT production_order_id, m.item_id, location_id, quantity, movement_id FROM m, production.production_order WHERE order_no = 'UE-2026-0003';
    UPDATE production.production_order SET received_quantity = received_quantity + 4 WHERE order_no = 'UE-2026-0003';"

# Half move stock one way and half the other. Posting in location order prevents deadlocks.
run "Transfer 1 each in opposite directions" 20 "
    WITH l AS (SELECT (SELECT location_id FROM inventory.stock_location WHERE location_code = 'DEPO-ANA') AS a,
                      (SELECT location_id FROM inventory.stock_location WHERE location_code = 'STORE-IST-01') AS b, item_id FROM core.item WHERE item_code = 'BL-0001')
    INSERT INTO inventory.stock_movement (movement_type, location_id, item_id, quantity, moved_on, recorded_by, reason)
    SELECT CASE WHEN (:n % 2 = 0) = (side = 1) THEN 'TRANSFER_OUT' ELSE 'TRANSFER_IN' END, CASE side WHEN 1 THEN LEAST(a, b) ELSE GREATEST(a, b) END, item_id, 1, '2026-12-01', 1, 'RACE-' || :n
    FROM l, generate_series(1, 2) AS side ORDER BY side;
    INSERT INTO inventory.stock_transfer (item_id, quantity, from_location_id, to_location_id, out_movement_id, in_movement_id)
    SELECT o.item_id, 1, o.location_id, i.location_id, o.movement_id, i.movement_id FROM inventory.stock_movement o, inventory.stock_movement i
    WHERE o.movement_type = 'TRANSFER_OUT' AND i.movement_type = 'TRANSFER_IN' AND o.reason = 'RACE-' || :n AND i.reason = o.reason;"

psql -X -q -v ON_ERROR_STOP=1 -d "$db" -f consistency-checks.sql
[ "$failed" -eq 0 ] && echo "Concurrency test passed" || { echo "Concurrency test FAILED"; exit 1; }
