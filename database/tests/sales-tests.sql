-- Tests for 04-sales.sql. Run with psql. Everything is rolled back.
BEGIN;
\ir helpers.sql

DO $$
DECLARE
    person INTEGER;
    buyer INTEGER;
    chair INTEGER;
    desk INTEGER;
    store INTEGER;
    sale INTEGER;
    line INTEGER;
    issue INTEGER;
    invoice INTEGER;
    payment INTEGER;
    credit INTEGER;
    invoice_line_sql TEXT := 'INSERT INTO sales.customer_invoice_line (invoice_id, line_no, order_id, order_line_id, item_id, quantity, unit_price, tax_rate) VALUES (%s, 9, %s, %s, %s, 1, 1, 20)';
    desk_movement INTEGER;
    other_sale INTEGER;
    other_line INTEGER;
    return_sql TEXT := 'INSERT INTO sales.sales_return (credit_note_id, order_id, order_line_id, item_id, location_id, quantity, movement_id) VALUES (%s, %s, %s, %s, %s, %s, %s)';
    order_sql TEXT := 'INSERT INTO sales.sales_order (order_no, customer_id, ordered_on, currency_code, created_by) VALUES (''TEST-2'', %s, ''2026-11-01'', %L, %s)';
    line_sql TEXT := 'INSERT INTO sales.sales_order_line (order_id, line_no, item_id, quantity, unit_price, tax_rate) VALUES (%s, %s, %s, %s, %s, %s)';
    shipment_sql TEXT := 'INSERT INTO sales.shipment (order_line_id, item_id, location_id, quantity, movement_id) VALUES (%s, %s, %s, %s, %s)';
    invoice_sql TEXT := 'INSERT INTO sales.customer_invoice (invoice_no, order_id, issued_on, due_on, subtotal_amount, tax_amount, issued_by) VALUES (''TEST-2'', %s, ''2026-11-03'', %L, 1, 0, %s)';
    payment_sql TEXT := 'INSERT INTO sales.customer_payment (payment_no, invoice_id, paid_on, amount, recorded_by, reverses_payment_id) VALUES (''TEST-X'', %s, ''2026-11-04'', %s, %s, %L)';
BEGIN
    INSERT INTO core.employee (employee_no, first_name, last_name) VALUES ('TEST-1', 'Test', 'Employee') RETURNING employee_id INTO person;
    INSERT INTO core.customer (customer_code, customer_name, customer_type) VALUES ('TEST-1', 'Test', 'INDIVIDUAL') RETURNING customer_id INTO buyer;
    INSERT INTO core.item (item_code, item_name, category_code, unit_code, is_sellable, list_price)
    VALUES ('TEST-CHAIR', 'Chair', 'FINISHED_GOOD', 'PIECE', TRUE, 2500) RETURNING item_id INTO chair;
    INSERT INTO core.item (item_code, item_name, category_code, unit_code, is_sellable, list_price)
    VALUES ('TEST-DESK', 'Desk', 'FINISHED_GOOD', 'PIECE', TRUE, 4950) RETURNING item_id INTO desk;
    INSERT INTO inventory.stock_location (location_code, location_name, location_type)
    VALUES ('TEST-STORE', 'Test store', 'STORE') RETURNING location_id INTO store;

    -- Orders
    INSERT INTO sales.sales_order (order_no, customer_id, ordered_on, currency_code, created_by)
    VALUES ('TEST-1', buyer, '2026-11-01', 'TRY', person) RETURNING order_id INTO sale;
    INSERT INTO sales.sales_order_line (order_id, line_no, item_id, quantity, unit_price, tax_rate)
    VALUES (sale, 1, chair, 2, 2500, 20) RETURNING order_line_id INTO line;
    PERFORM pg_temp.must_fail('sales_order_currency_code_check', format(order_sql, buyer, '12', person));
    PERFORM pg_temp.must_fail('sales_order_line_order_id_line_no_key', format(line_sql, sale, 1, chair, 1, 2500, 20));
    PERFORM pg_temp.must_fail('sales_order_line_line_no_check', format(line_sql, sale, 0, chair, 1, 2500, 20));
    PERFORM pg_temp.must_fail('sales_order_line_quantity_check', format(line_sql, sale, 2, chair, 0, 2500, 20));
    PERFORM pg_temp.must_fail('sales_order_line_unit_price_check', format(line_sql, sale, 2, chair, 1, -1, 20));
    PERFORM pg_temp.must_fail('sales_order_line_tax_rate_check', format(line_sql, sale, 2, chair, 1, 2500, '''NaN'''));
    PERFORM pg_temp.must_fail('sales_order_status_check', format('UPDATE sales.sales_order SET status = ''OPEN'' WHERE order_id = %s', sale));

    -- Shipments
    INSERT INTO inventory.stock_movement (movement_type, location_id, item_id, quantity, moved_on, recorded_by)
    VALUES ('RECEIPT', store, desk, 2, '2026-11-01', person) RETURNING movement_id INTO desk_movement;
    INSERT INTO inventory.stock_movement (movement_type, location_id, item_id, quantity, moved_on, recorded_by)
    VALUES ('RECEIPT', store, chair, 10, '2026-11-01', person);
    INSERT INTO inventory.stock_movement (movement_type, location_id, item_id, quantity, moved_on, recorded_by)
    VALUES ('SALE_ISSUE', store, chair, 2, '2026-11-02', person) RETURNING movement_id INTO issue;
    PERFORM pg_temp.must_fail('shipment_matches_order', format(shipment_sql, line, desk, store, 2, desk_movement));
    PERFORM pg_temp.must_fail('shipment_matches_movement', format(shipment_sql, line, chair, store, 1, issue));
    PERFORM pg_temp.must_fail('shipment_matches_movement', format(
        'WITH m AS (INSERT INTO inventory.stock_movement (movement_type, location_id, item_id, quantity, moved_on, recorded_by) VALUES (''RECEIPT'', %s, %s, 2, ''2026-11-02'', %s) RETURNING movement_id) '
        'INSERT INTO sales.shipment (order_line_id, item_id, location_id, quantity, movement_id) SELECT %s, %s, %s, 2, movement_id FROM m',
        store, chair, person, line, chair, store));
    INSERT INTO sales.shipment (order_line_id, item_id, location_id, quantity, movement_id) VALUES (line, chair, store, 2, issue);
    UPDATE sales.sales_order_line SET shipped_quantity = shipped_quantity + 2 WHERE order_line_id = line;
    PERFORM pg_temp.must_fail('shipment_movement_id_key', format(shipment_sql, line, chair, store, 2, issue));
    PERFORM pg_temp.must_fail('shipped_within_ordered', format('UPDATE sales.sales_order_line SET shipped_quantity = shipped_quantity + 1 WHERE order_line_id = %s', line));

    -- Invoices
    PERFORM pg_temp.must_fail('due_after_issue', format(invoice_sql, sale, '2026-11-02', person));
    INSERT INTO sales.customer_invoice (invoice_no, order_id, issued_on, due_on, subtotal_amount, tax_amount, issued_by)
    VALUES ('TEST-1', sale, '2026-11-03', '2026-11-30', 5000, 1000, person) RETURNING invoice_id INTO invoice;
    PERFORM pg_temp.must_fail('invoice_line_matches_order', format(invoice_line_sql, invoice, sale, line, desk));
    INSERT INTO sales.customer_invoice_line (invoice_id, line_no, order_id, order_line_id, item_id, quantity, unit_price, tax_rate)
    VALUES (invoice, 1, sale, line, chair, 2, 2500, 20);
    UPDATE sales.sales_order_line SET invoiced_quantity = invoiced_quantity + 2 WHERE order_line_id = line;
    PERFORM pg_temp.must_fail('invoiced_within_shipped', format('UPDATE sales.sales_order_line SET invoiced_quantity = invoiced_quantity + 1 WHERE order_line_id = %s', line));
    PERFORM pg_temp.must_fail('cancelled_invoice_is_credited', format('UPDATE sales.customer_invoice SET status = ''CANCELLED'' WHERE invoice_id = %s', invoice));
    EXECUTE format(invoice_sql, sale, '2026-11-30', person);    -- an order can have several invoices

    -- Payments
    PERFORM pg_temp.must_fail('customer_payment_invoice_id_fkey', format(payment_sql, -1, 1, person, NULL));
    PERFORM pg_temp.must_fail('customer_payment_amount_check', format(payment_sql, invoice, 0, person, NULL));
    INSERT INTO sales.customer_payment (payment_no, invoice_id, paid_on, amount, recorded_by)
    VALUES ('TEST-1', invoice, '2026-11-04', 6000, person) RETURNING payment_id INTO payment;
    UPDATE sales.customer_invoice SET paid_amount = paid_amount + 6000 WHERE invoice_id = invoice;
    PERFORM pg_temp.must_fail('paid_within_total', format('UPDATE sales.customer_invoice SET paid_amount = paid_amount + 0.01 WHERE invoice_id = %s', invoice));
    PERFORM pg_temp.must_fail('reversal_matches_payment', format(payment_sql, invoice, 5999, person, payment));
    INSERT INTO sales.customer_payment (payment_no, invoice_id, paid_on, amount, recorded_by, reverses_payment_id)
    VALUES ('TEST-2', invoice, '2026-11-05', 6000, person, payment);
    UPDATE sales.customer_invoice SET paid_amount = paid_amount - 6000 WHERE invoice_id = invoice;
    PERFORM pg_temp.must_fail('customer_payment_reverses_payment_id_key', format(payment_sql, invoice, 6000, person, payment));

    -- Return one chair (3000 with tax), credit it and refund it
    INSERT INTO sales.customer_payment (payment_no, invoice_id, paid_on, amount, recorded_by) VALUES ('TEST-3', invoice, '2026-11-06', 6000, person);
    UPDATE sales.customer_invoice SET paid_amount = paid_amount + 6000 WHERE invoice_id = invoice;
    PERFORM pg_temp.must_fail('refunded_within_overpaid', format('UPDATE sales.customer_invoice SET refunded_amount = 1 WHERE invoice_id = %s', invoice));
    INSERT INTO sales.credit_note (credit_note_no, invoice_id, order_id, issued_on, reason, subtotal_amount, tax_amount, issued_by)
    VALUES ('TEST-1', invoice, sale, '2026-11-07', 'Returned', 2500, 500, person) RETURNING credit_note_id INTO credit;
    UPDATE sales.customer_invoice SET credited_amount = credited_amount + 3000 WHERE invoice_id = invoice;
    INSERT INTO inventory.stock_movement (movement_type, location_id, item_id, quantity, moved_on, recorded_by)
    VALUES ('SALE_RETURN', store, chair, 1, '2026-11-07', person) RETURNING movement_id INTO issue;
    PERFORM pg_temp.must_fail('return_matches_movement', format(return_sql, credit, sale, line, chair, store, 2, issue));
    -- Another order's return can't use this credit note
    INSERT INTO sales.sales_order (order_no, customer_id, ordered_on, currency_code, created_by)
    VALUES ('TEST-3', buyer, '2026-11-01', 'TRY', person) RETURNING order_id INTO other_sale;
    INSERT INTO sales.sales_order_line (order_id, line_no, item_id, quantity, unit_price, tax_rate)
    VALUES (other_sale, 1, chair, 1, 2500, 20) RETURNING order_line_id INTO other_line;
    PERFORM pg_temp.must_fail('return_matches_credit_note', format(return_sql, credit, other_sale, other_line, chair, store, 1, issue));
    PERFORM pg_temp.must_fail('return_matches_order', format(return_sql, credit, sale, other_line, chair, store, 1, issue));
    INSERT INTO sales.sales_return (credit_note_id, order_id, order_line_id, item_id, location_id, quantity, movement_id) VALUES (credit, sale, line, chair, store, 1, issue);
    UPDATE sales.sales_order_line SET returned_quantity = returned_quantity + 1 WHERE order_line_id = line;
    PERFORM pg_temp.must_fail('returned_within_shipped', format('UPDATE sales.sales_order_line SET returned_quantity = returned_quantity + 2 WHERE order_line_id = %s', line));
    PERFORM pg_temp.must_fail('credited_within_total', format('UPDATE sales.customer_invoice SET credited_amount = credited_amount + 3000.01 WHERE invoice_id = %s', invoice));
    PERFORM pg_temp.must_fail('refunded_within_overpaid', format('UPDATE sales.customer_invoice SET refunded_amount = 3000.01 WHERE invoice_id = %s', invoice));
    INSERT INTO sales.customer_payment (payment_no, invoice_id, payment_type, paid_on, amount, recorded_by) VALUES ('TEST-4', invoice, 'REFUND', '2026-11-08', 3000, person);
    UPDATE sales.customer_invoice SET refunded_amount = refunded_amount + 3000 WHERE invoice_id = invoice;
    PERFORM pg_temp.must_fail('refunded_within_overpaid', format('UPDATE sales.customer_invoice SET paid_amount = 0 WHERE invoice_id = %s', invoice));
    PERFORM pg_temp.must_fail('reversal_matches_credit_note', format(
        'INSERT INTO sales.credit_note (credit_note_no, invoice_id, order_id, issued_on, reason, subtotal_amount, tax_amount, issued_by, reverses_credit_note_id) VALUES (''TEST-X'', %s, %s, ''2026-11-08'', ''x'', 1, 0, %s, %s)',
        invoice, sale, person, credit));
    IF (SELECT total_amount - credited_amount - paid_amount + refunded_amount FROM sales.customer_invoice WHERE invoice_id = invoice) <> 0 THEN
        RAISE EXCEPTION 'The invoice should be settled after the refund';
    END IF;

    -- Posted records are final
    PERFORM pg_temp.must_fail('posted_records_are_final', 'UPDATE sales.customer_invoice SET subtotal_amount = 1');
    PERFORM pg_temp.must_fail('posted_records_are_final', 'DELETE FROM sales.customer_invoice_line');
    PERFORM pg_temp.must_fail('posted_records_are_final', 'DELETE FROM sales.credit_note');
    PERFORM pg_temp.must_fail('posted_records_are_final', 'DELETE FROM sales.sales_return');
    PERFORM pg_temp.must_fail('posted_records_are_final', 'DELETE FROM sales.shipment');
    PERFORM pg_temp.must_fail('posted_records_are_final', 'UPDATE sales.customer_payment SET amount = 1');
    PERFORM pg_temp.must_fail('posted_records_are_final', 'TRUNCATE sales.customer_payment');

    RAISE NOTICE 'Sales tests passed';
END;
$$;

ROLLBACK;
