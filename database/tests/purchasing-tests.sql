-- Tests for 06-purchasing.sql. Run with psql. Everything is rolled back.
BEGIN;
\ir helpers.sql

DO $$
DECLARE
    person INTEGER; department INTEGER; depot INTEGER; seller INTEGER; other_seller INTEGER;
    board INTEGER; handle INTEGER;
    request INTEGER; request_line INTEGER; purchase INTEGER; purchase_line INTEGER; other_purchase INTEGER; other_line INTEGER;
    movement INTEGER; receipt INTEGER; receipt_line INTEGER; invoice INTEGER; payment INTEGER; credit INTEGER; other_invoice INTEGER; other_credit INTEGER;
    order_line_sql TEXT := 'INSERT INTO purchasing.purchase_order_line (order_id, line_no, requisition_line_id, item_id, quantity, unit_price) VALUES (%s, 9, %s, %s, 1, 1)';
    receipt_line_sql TEXT := 'INSERT INTO purchasing.goods_receipt_line (receipt_id, line_no, order_id, order_line_id, item_id, location_id, accepted_quantity, rejected_quantity, movement_id) VALUES (%s, 9, %s, %s, %s, %s, %s, %s, %L)';
    invoice_sql TEXT := 'INSERT INTO purchasing.supplier_invoice (invoice_no, order_id, supplier_id, currency_code, issued_on, due_on, subtotal_amount, tax_amount, recorded_by) VALUES (%L, %s, %s, %L, ''2026-11-05'', ''2026-12-05'', 1, 0, %s)';
    allocation_sql TEXT := 'INSERT INTO purchasing.supplier_payment_allocation (payment_id, invoice_id, supplier_id, currency_code, amount) VALUES (%s, %s, %s, ''TRY'', 1)';
BEGIN
    INSERT INTO core.employee (employee_no, first_name, last_name) VALUES ('TEST-1', 'Test', 'Employee') RETURNING employee_id INTO person;
    INSERT INTO core.department (department_code, department_name) VALUES ('TEST-1', 'Test department') RETURNING department_id INTO department;
    INSERT INTO core.supplier (supplier_code, supplier_name) VALUES ('TEST-1', 'Test') RETURNING supplier_id INTO seller;
    INSERT INTO core.supplier (supplier_code, supplier_name) VALUES ('TEST-2', 'Other') RETURNING supplier_id INTO other_seller;
    INSERT INTO inventory.stock_location (location_code, location_name, location_type) VALUES ('TEST-DEPOT', 'Test', 'WAREHOUSE') RETURNING location_id INTO depot;
    INSERT INTO core.item (item_code, item_name, category_code, unit_code, is_purchasable) VALUES ('TEST-BOARD', 'Board', 'RAW_MATERIAL', 'PIECE', TRUE) RETURNING item_id INTO board;
    INSERT INTO core.item (item_code, item_name, category_code, unit_code, is_purchasable) VALUES ('TEST-HANDLE', 'Handle', 'COMPONENT', 'PIECE', TRUE) RETURNING item_id INTO handle;
    INSERT INTO purchasing.item_supplier (item_id, supplier_id, unit_price, currency_code, is_preferred) VALUES (board, seller, 100, 'TRY', TRUE);
    PERFORM pg_temp.must_fail('one_preferred_supplier', format('INSERT INTO purchasing.item_supplier (item_id, supplier_id, unit_price, currency_code, is_preferred) VALUES (%s, %s, 90, ''TRY'', TRUE)', board, other_seller));

    -- Requisition and order
    INSERT INTO purchasing.purchase_requisition (requisition_no, department_id, requested_by, requested_on, required_by)
    VALUES ('TEST-1', department, person, '2026-11-01', '2026-11-10') RETURNING requisition_id INTO request;
    INSERT INTO purchasing.purchase_requisition_line (requisition_id, line_no, item_id, quantity) VALUES (request, 1, board, 10) RETURNING requisition_line_id INTO request_line;
    PERFORM pg_temp.must_fail('approved_requisition_has_approver', format('UPDATE purchasing.purchase_requisition SET status = ''APPROVED'' WHERE requisition_id = %s', request));
    INSERT INTO purchasing.purchase_order (order_no, supplier_id, ordered_on, expected_on, payment_terms_days, currency_code, created_by)
    VALUES ('TEST-1', seller, '2026-11-02', '2026-11-05', 30, 'TRY', person) RETURNING order_id INTO purchase;
    PERFORM pg_temp.must_fail('approved_order_has_approver', format('UPDATE purchasing.purchase_order SET status = ''APPROVED'' WHERE order_id = %s', purchase));
    UPDATE purchasing.purchase_order SET status = 'SENT', approved_by = person WHERE order_id = purchase;
    PERFORM pg_temp.must_fail('order_matches_requisition', format(order_line_sql, purchase, request_line, handle));
    INSERT INTO purchasing.purchase_order_line (order_id, line_no, requisition_line_id, item_id, quantity, unit_price)
    VALUES (purchase, 1, request_line, board, 10, 100) RETURNING order_line_id INTO purchase_line;
    INSERT INTO purchasing.purchase_order (order_no, supplier_id, ordered_on, expected_on, payment_terms_days, currency_code, created_by)
    VALUES ('TEST-2', seller, '2026-11-02', '2026-11-05', 30, 'TRY', person) RETURNING order_id INTO other_purchase;
    INSERT INTO purchasing.purchase_order_line (order_id, line_no, item_id, quantity, unit_price) VALUES (other_purchase, 1, board, 10, 100) RETURNING order_line_id INTO other_line;

    -- Receipt: 8 accepted into stock, 2 rejected
    INSERT INTO purchasing.goods_receipt (receipt_no, order_id, location_id, delivery_note_no, received_on, received_by)
    VALUES ('TEST-1', purchase, depot, 'N1', '2026-11-04', person) RETURNING receipt_id INTO receipt;
    INSERT INTO inventory.stock_movement (movement_type, location_id, item_id, quantity, moved_on, recorded_by)
    VALUES ('RECEIPT', depot, board, 8, '2026-11-04', person) RETURNING movement_id INTO movement;
    PERFORM pg_temp.must_fail('accepted_goods_have_movement', format(receipt_line_sql, receipt, purchase, purchase_line, board, depot, 8, 0, NULL));
    PERFORM pg_temp.must_fail('receipt_line_matches_movement', format(receipt_line_sql, receipt, purchase, purchase_line, board, depot, 9, 0, movement));
    PERFORM pg_temp.must_fail('receipt_line_matches_order', format(receipt_line_sql, receipt, purchase, other_line, board, depot, 8, 0, movement));
    PERFORM pg_temp.must_fail('receipt_line_matches_receipt', format(receipt_line_sql, receipt, other_purchase, other_line, board, depot, 8, 0, movement));
    PERFORM pg_temp.must_fail('rejection_has_reason', format(receipt_line_sql, receipt, purchase, purchase_line, board, depot, 0, 2, NULL));
    INSERT INTO purchasing.goods_receipt_line (receipt_id, line_no, order_id, order_line_id, item_id, location_id, accepted_quantity, rejected_quantity, rejection_reason, movement_id)
    VALUES (receipt, 1, purchase, purchase_line, board, depot, 8, 2, 'Damaged', movement) RETURNING receipt_line_id INTO receipt_line;
    UPDATE purchasing.purchase_order_line SET received_quantity = 8 WHERE order_line_id = purchase_line;
    PERFORM pg_temp.must_fail('received_within_ordered', format('UPDATE purchasing.purchase_order_line SET received_quantity = received_quantity + 3 WHERE order_line_id = %s', purchase_line));
    IF (SELECT quantity_on_hand FROM inventory.stock_balance WHERE item_id = board AND location_id = depot) <> 8 THEN
        RAISE EXCEPTION 'Accepted goods should be in stock';
    END IF;

    -- Invoice: 8 boards at 100 plus 20% tax
    PERFORM pg_temp.must_fail('invoice_matches_order', format(invoice_sql, 'TEST-X', purchase, other_seller, 'TRY', person));
    PERFORM pg_temp.must_fail('invoice_matches_order', format(invoice_sql, 'TEST-X', purchase, seller, 'USD', person));
    INSERT INTO purchasing.supplier_invoice (invoice_no, order_id, supplier_id, currency_code, issued_on, due_on, subtotal_amount, tax_amount, recorded_by)
    VALUES ('TEST-1', purchase, seller, 'TRY', '2026-11-05', '2026-12-05', 800, 160, person) RETURNING invoice_id INTO invoice;
    PERFORM pg_temp.must_fail('supplier_invoice_number_used_once', format(invoice_sql, 'TEST-1', purchase, seller, 'TRY', person));
    INSERT INTO purchasing.supplier_invoice (invoice_no, order_id, supplier_id, currency_code, issued_on, due_on, subtotal_amount, tax_amount, recorded_by, status)
    VALUES ('TEST-1', purchase, seller, 'TRY', '2026-11-05', '2026-12-05', 0, 0, person, 'CANCELLED');  -- a cancelled one doesn't keep its number
    PERFORM pg_temp.must_fail('invoice_line_matches_receipt', format('INSERT INTO purchasing.supplier_invoice_line (invoice_id, line_no, order_id, receipt_line_id, item_id, quantity, unit_price, tax_rate) VALUES (%s, 1, %s, %s, %s, 8, 100, 20)', invoice, purchase, receipt_line, handle));
    INSERT INTO purchasing.supplier_invoice_line (invoice_id, line_no, order_id, receipt_line_id, item_id, quantity, unit_price, tax_rate)
    VALUES (invoice, 1, purchase, receipt_line, board, 8, 100, 20);
    UPDATE purchasing.goods_receipt_line SET billed_quantity = billed_quantity + 8 WHERE receipt_line_id = receipt_line;
    PERFORM pg_temp.must_fail('billed_within_accepted', format('UPDATE purchasing.goods_receipt_line SET billed_quantity = billed_quantity + 8 WHERE receipt_line_id = %s', receipt_line));

    -- Payment
    PERFORM pg_temp.must_fail('paid_invoice_has_approver', format('UPDATE purchasing.supplier_invoice SET paid_amount = 960 WHERE invoice_id = %s', invoice));
    UPDATE purchasing.supplier_invoice SET due_on = '2026-12-06' WHERE invoice_id = invoice;  -- can be corrected until approved
    UPDATE purchasing.supplier_invoice SET status = 'APPROVED', approved_by = person WHERE invoice_id = invoice;
    PERFORM pg_temp.must_fail('posted_records_are_final', format('UPDATE purchasing.supplier_invoice SET subtotal_amount = 1800 WHERE invoice_id = %s', invoice));
    PERFORM pg_temp.must_fail('posted_records_are_final', format('UPDATE purchasing.supplier_invoice SET approved_by = NULL, status = ''RECEIVED'' WHERE invoice_id = %s', invoice));
    INSERT INTO purchasing.supplier_payment (payment_no, supplier_id, paid_on, payment_method, currency_code, amount, recorded_by)
    VALUES ('TEST-2', other_seller, '2026-11-20', 'EFT', 'TRY', 960, person) RETURNING payment_id INTO payment;
    PERFORM pg_temp.must_fail('allocation_matches_payment', format(allocation_sql, payment, invoice, seller));
    PERFORM pg_temp.must_fail('allocation_matches_invoice', format(allocation_sql, payment, invoice, other_seller));
    INSERT INTO purchasing.supplier_payment (payment_no, supplier_id, paid_on, payment_method, currency_code, amount, recorded_by)
    VALUES ('TEST-1', seller, '2026-11-20', 'EFT', 'TRY', 960, person) RETURNING payment_id INTO payment;
    INSERT INTO purchasing.supplier_payment_allocation (payment_id, invoice_id, supplier_id, currency_code, amount)
    VALUES (payment, invoice, seller, 'TRY', 600), (payment, invoice, seller, 'TRY', 360);
    UPDATE purchasing.supplier_payment SET allocated_amount = allocated_amount + 960 WHERE payment_id = payment;
    UPDATE purchasing.supplier_invoice SET paid_amount = paid_amount + 960 WHERE invoice_id = invoice;
    PERFORM pg_temp.must_fail('allocated_within_payment', format('UPDATE purchasing.supplier_payment SET allocated_amount = allocated_amount + 0.01 WHERE payment_id = %s', payment));
    PERFORM pg_temp.must_fail('paid_within_total', format('UPDATE purchasing.supplier_invoice SET paid_amount = paid_amount + 0.01 WHERE invoice_id = %s', invoice));

    -- Return one board, then link the supplier's credit note
    PERFORM pg_temp.must_fail('return_matches_movement', format(
        'WITH m AS (INSERT INTO inventory.stock_movement (movement_type, location_id, item_id, quantity, moved_on, recorded_by) VALUES (''RECEIPT'', %s, %s, 1, ''2026-11-21'', %s) RETURNING movement_id) '
        'INSERT INTO purchasing.purchase_return (order_id, receipt_line_id, item_id, location_id, quantity, movement_id, reason) SELECT %s, %s, %s, %s, 1, movement_id, ''Warped'' FROM m',
        depot, board, person, purchase, receipt_line, board, depot));
    INSERT INTO inventory.stock_movement (movement_type, location_id, item_id, quantity, moved_on, recorded_by)
    VALUES ('PURCHASE_RETURN', depot, board, 1, '2026-11-21', person) RETURNING movement_id INTO movement;
    INSERT INTO purchasing.purchase_return (order_id, receipt_line_id, item_id, location_id, quantity, movement_id, reason) VALUES (purchase, receipt_line, board, depot, 1, movement, 'Warped');
    UPDATE purchasing.goods_receipt_line SET returned_quantity = 1 WHERE receipt_line_id = receipt_line;
    PERFORM pg_temp.must_fail('returned_within_accepted', format('UPDATE purchasing.goods_receipt_line SET returned_quantity = 9 WHERE receipt_line_id = %s', receipt_line));
    INSERT INTO purchasing.supplier_credit_note (credit_note_no, invoice_id, order_id, issued_on, reason, subtotal_amount, tax_amount, recorded_by)
    VALUES ('TEST-1', invoice, purchase, '2026-11-22', 'Warped', 100, 20, person) RETURNING credit_note_id INTO credit;
    INSERT INTO purchasing.supplier_invoice (invoice_no, order_id, supplier_id, currency_code, issued_on, due_on, subtotal_amount, tax_amount, recorded_by)
    VALUES ('TEST-9', other_purchase, seller, 'TRY', '2026-11-05', '2026-12-05', 100, 20, person) RETURNING invoice_id INTO other_invoice;
    INSERT INTO purchasing.supplier_credit_note (credit_note_no, invoice_id, order_id, issued_on, reason, subtotal_amount, tax_amount, recorded_by)
    VALUES ('TEST-9', other_invoice, other_purchase, '2026-11-22', 'Other', 100, 20, person) RETURNING credit_note_id INTO other_credit;
    PERFORM pg_temp.must_fail('return_matches_credit_note', format('UPDATE purchasing.purchase_return SET credit_note_id = %s WHERE receipt_line_id = %s', other_credit, receipt_line));
    UPDATE purchasing.purchase_return SET credit_note_id = credit WHERE receipt_line_id = receipt_line;
    UPDATE purchasing.supplier_invoice SET credited_amount = 120 WHERE invoice_id = invoice;
    PERFORM pg_temp.must_fail('refunded_within_overpaid', format('UPDATE purchasing.supplier_invoice SET refunded_amount = 120.01 WHERE invoice_id = %s', invoice));

    -- Posted records are final
    PERFORM pg_temp.must_fail('posted_records_are_final', 'DELETE FROM purchasing.goods_receipt');
    PERFORM pg_temp.must_fail('posted_records_are_final', 'UPDATE purchasing.goods_receipt_line SET accepted_quantity = 1');
    PERFORM pg_temp.must_fail('posted_records_are_final', 'UPDATE purchasing.purchase_return SET quantity = 2');
    PERFORM pg_temp.must_fail('posted_records_are_final', 'UPDATE purchasing.supplier_payment SET amount = 1');
    PERFORM pg_temp.must_fail('posted_records_are_final', 'DELETE FROM purchasing.supplier_payment_allocation');
    PERFORM pg_temp.must_fail('posted_records_are_final', 'DELETE FROM purchasing.supplier_credit_note');
    PERFORM pg_temp.must_fail('posted_records_are_final', 'DELETE FROM purchasing.supplier_invoice');
    PERFORM pg_temp.must_fail('posted_records_are_final', 'TRUNCATE purchasing.supplier_invoice CASCADE');
    PERFORM pg_temp.must_fail('posted_records_are_final', 'UPDATE purchasing.supplier_invoice_line SET quantity = 80');
    PERFORM pg_temp.must_fail('posted_records_are_final', 'DELETE FROM purchasing.supplier_invoice_line');

    RAISE NOTICE 'Purchasing tests passed';
END;
$$;

ROLLBACK;
