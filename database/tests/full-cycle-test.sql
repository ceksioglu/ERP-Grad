-- One table through all four cycles: hire staff, buy materials, build it, sell it, get paid.
-- Follows the same steps the backend will. Everything is rolled back.
BEGIN;
\ir helpers.sql

CREATE FUNCTION pg_temp.move(type TEXT, location INTEGER, item INTEGER, qty NUMERIC, moved DATE, employee INTEGER)
RETURNS INTEGER LANGUAGE sql AS $$
    INSERT INTO inventory.stock_movement (movement_type, location_id, item_id, quantity, moved_on, recorded_by)
    VALUES (type, location, item, qty, moved, employee) RETURNING movement_id;
$$;

-- Hires someone into a department and returns the employee.
CREATE FUNCTION pg_temp.hire(code TEXT, title TEXT, department INTEGER) RETURNS INTEGER LANGUAGE plpgsql AS $$
DECLARE
    person INTEGER;
    job INTEGER;
    post INTEGER;
BEGIN
    INSERT INTO core.employee (employee_no, first_name, last_name) VALUES (code, 'Test', title) RETURNING employee_id INTO person;
    INSERT INTO hr.employment (employee_id, hired_on) VALUES (person, '2026-09-01') RETURNING employment_id INTO job;
    INSERT INTO hr.position (position_code, position_title) VALUES (code, title) RETURNING position_id INTO post;
    INSERT INTO hr.assignment (employment_id, department_id, position_id, starts_on) VALUES (job, department, post, '2026-09-01');
    INSERT INTO hr.salary (employment_id, starts_on, monthly_salary) VALUES (job, '2026-09-01', 40000);
    RETURN person;
END;
$$;

DO $$
DECLARE
    department INTEGER; manager INTEGER; buyer INTEGER; keeper INTEGER; seller INTEGER; accountant INTEGER;
    client INTEGER; vendor INTEGER; depot INTEGER; wood INTEGER; dining_table INTEGER;
    sale INTEGER; sale_line INTEGER; recipe INTEGER; steps INTEGER; center INTEGER; plan INTEGER; plan_line INTEGER; work INTEGER;
    request INTEGER; request_line INTEGER; purchase INTEGER; purchase_line INTEGER; receipt INTEGER; receipt_line INTEGER;
    bill INTEGER; payment INTEGER; invoice INTEGER; sent INTEGER; moved INTEGER;
BEGIN
    -- H2R: hire the people who do the work
    INSERT INTO core.department (department_code, department_name) VALUES ('TEST-ALL', 'Full cycle test') RETURNING department_id INTO department;
    manager    := pg_temp.hire('TEST-MGR', 'Manager', department);
    buyer      := pg_temp.hire('TEST-BUY', 'Buyer', department);
    keeper     := pg_temp.hire('TEST-WHS', 'Warehouse keeper', department);
    seller     := pg_temp.hire('TEST-SAL', 'Seller', department);
    accountant := pg_temp.hire('TEST-ACC', 'Accountant', department);

    INSERT INTO core.customer (customer_code, customer_name, customer_type) VALUES ('TEST-ALL', 'Test', 'INDIVIDUAL') RETURNING customer_id INTO client;
    INSERT INTO core.supplier (supplier_code, supplier_name) VALUES ('TEST-ALL', 'Test') RETURNING supplier_id INTO vendor;
    INSERT INTO inventory.stock_location (location_code, location_name, location_type) VALUES ('TEST-ALL', 'Test', 'WAREHOUSE') RETURNING location_id INTO depot;
    INSERT INTO core.item (item_code, item_name, category_code, unit_code, is_purchasable, is_consumable)
    VALUES ('TEST-WOOD', 'Wood', 'RAW_MATERIAL', 'M3', TRUE, TRUE) RETURNING item_id INTO wood;
    INSERT INTO core.item (item_code, item_name, category_code, unit_code, is_manufacturable, is_sellable, is_serialized, list_price)
    VALUES ('TEST-TABLE', 'Table', 'FINISHED_GOOD', 'PIECE', TRUE, TRUE, TRUE, 10000) RETURNING item_id INTO dining_table;

    -- O2C: a customer orders one table, which isn't in stock
    INSERT INTO sales.sales_order (order_no, customer_id, ordered_on, currency_code, created_by) VALUES ('TEST-ALL', client, '2026-10-01', 'TRY', seller) RETURNING order_id INTO sale;
    INSERT INTO sales.sales_order_line (order_id, line_no, item_id, quantity, unit_price, tax_rate) VALUES (sale, 1, dining_table, 1, 10000, 20) RETURNING order_line_id INTO sale_line;
    UPDATE sales.sales_order SET status = 'CONFIRMED' WHERE order_id = sale;
    PERFORM pg_temp.must_fail('stock_not_negative', format('SELECT pg_temp.move(''SALE_ISSUE'', %s, %s, 1, ''2026-10-01'', %s)', depot, dining_table, keeper));

    -- P2M: plan the table. It needs 0.5 m3 of wood, and there is none.
    INSERT INTO engineering.bom (item_id, revision, status, effective_from, approved_by) VALUES (dining_table, 'A', 'APPROVED', '2026-01-01', manager) RETURNING bom_id INTO recipe;
    INSERT INTO engineering.bom_line (bom_id, line_no, component_item_id, quantity_per) VALUES (recipe, 1, wood, 0.5);
    INSERT INTO engineering.work_center (work_center_code, work_center_name, department_id, capacity_hours_per_day) VALUES ('TEST-ALL', 'Test', department, 8) RETURNING work_center_id INTO center;
    INSERT INTO engineering.routing (item_id, revision, status) VALUES (dining_table, 'A', 'APPROVED') RETURNING routing_id INTO steps;
    INSERT INTO engineering.routing_operation (routing_id, operation_no, operation_name, work_center_id, run_minutes_per_unit) VALUES (steps, 10, 'Build', center, 60);
    INSERT INTO planning.production_plan (plan_no, plan_name, period_start, period_end, status, created_by, approved_by)
    VALUES ('TEST-ALL', 'Test', '2026-10-01', '2026-10-31', 'APPROVED', manager, manager) RETURNING production_plan_id INTO plan;
    INSERT INTO planning.production_plan_line (production_plan_id, line_no, item_id, sales_order_line_id, planned_quantity, planned_start_date, planned_finish_date)
    VALUES (plan, 1, dining_table, sale_line, 1, '2026-10-15', '2026-10-20') RETURNING production_plan_line_id INTO plan_line;
    UPDATE sales.sales_order_line SET planned_quantity = planned_quantity + 1 WHERE order_line_id = sale_line;

    -- P2P: buy 1 m3 of wood for the plan. 0.8 is accepted and 0.2 rejected.
    INSERT INTO purchasing.purchase_requisition (requisition_no, department_id, production_plan_id, requested_by, requested_on, required_by, status, approved_by)
    VALUES ('TEST-ALL', department, plan, manager, '2026-10-02', '2026-10-14', 'APPROVED', manager) RETURNING requisition_id INTO request;
    INSERT INTO purchasing.purchase_requisition_line (requisition_id, line_no, item_id, quantity) VALUES (request, 1, wood, 1) RETURNING requisition_line_id INTO request_line;
    INSERT INTO purchasing.purchase_order (order_no, supplier_id, ordered_on, expected_on, payment_terms_days, currency_code, status, created_by, approved_by)
    VALUES ('TEST-ALL', vendor, '2026-10-03', '2026-10-10', 30, 'TRY', 'SENT', buyer, manager) RETURNING order_id INTO purchase;
    INSERT INTO purchasing.purchase_order_line (order_id, line_no, requisition_line_id, item_id, quantity, unit_price)
    VALUES (purchase, 1, request_line, wood, 1, 5000) RETURNING order_line_id INTO purchase_line;
    INSERT INTO purchasing.goods_receipt (receipt_no, order_id, location_id, delivery_note_no, received_on, received_by)
    VALUES ('TEST-ALL', purchase, depot, 'TEST', '2026-10-10', keeper) RETURNING receipt_id INTO receipt;
    INSERT INTO purchasing.goods_receipt_line (receipt_id, line_no, order_id, order_line_id, item_id, location_id, accepted_quantity, rejected_quantity, rejection_reason, movement_id)
    VALUES (receipt, 1, purchase, purchase_line, wood, depot, 0.8, 0.2, 'Damp', pg_temp.move('RECEIPT', depot, wood, 0.8, '2026-10-10', keeper)) RETURNING receipt_line_id INTO receipt_line;
    UPDATE purchasing.purchase_order_line SET received_quantity = received_quantity + 0.8 WHERE order_line_id = purchase_line;

    -- The supplier bills 0.8 m3 (4000 + 800 tax) and is paid
    INSERT INTO purchasing.supplier_invoice (invoice_no, order_id, supplier_id, currency_code, issued_on, due_on, subtotal_amount, tax_amount, status, recorded_by, approved_by)
    VALUES ('TEST-ALL', purchase, vendor, 'TRY', '2026-10-11', '2026-11-10', 4000, 800, 'APPROVED', accountant, manager) RETURNING invoice_id INTO bill;
    INSERT INTO purchasing.supplier_invoice_line (invoice_id, line_no, order_id, receipt_line_id, item_id, quantity, unit_price, tax_rate)
    VALUES (bill, 1, purchase, receipt_line, wood, 0.8, 5000, 20);
    UPDATE purchasing.goods_receipt_line SET billed_quantity = billed_quantity + 0.8 WHERE receipt_line_id = receipt_line;
    INSERT INTO purchasing.supplier_payment (payment_no, supplier_id, paid_on, payment_method, currency_code, amount, recorded_by)
    VALUES ('TEST-ALL', vendor, '2026-11-01', 'EFT', 'TRY', 4800, accountant) RETURNING payment_id INTO payment;
    INSERT INTO purchasing.supplier_payment_allocation (payment_id, invoice_id, supplier_id, currency_code, amount) VALUES (payment, bill, vendor, 'TRY', 4800);
    UPDATE purchasing.supplier_payment SET allocated_amount = allocated_amount + 4800 WHERE payment_id = payment;
    UPDATE purchasing.supplier_invoice SET paid_amount = paid_amount + 4800 WHERE invoice_id = bill;

    -- P2M: build the table
    INSERT INTO production.production_order (order_no, production_plan_line_id, item_id, bom_id, routing_id, planned_quantity, status, planned_start_date, planned_finish_date, actual_start_date, responsible_employee_id)
    VALUES ('TEST-ALL', plan_line, dining_table, recipe, steps, 1, 'IN_PROGRESS', '2026-10-15', '2026-10-20', '2026-10-15', manager) RETURNING production_order_id INTO work;
    UPDATE planning.production_plan_line SET assigned_quantity = assigned_quantity + 1 WHERE production_plan_line_id = plan_line;
    INSERT INTO production.production_order_component (production_order_id, bom_id, component_item_id, required_quantity) VALUES (work, recipe, wood, 0.5);
    INSERT INTO production.material_movement (production_order_id, component_item_id, location_id, quantity, movement_id)
    VALUES (work, wood, depot, 0.5, pg_temp.move('PROD_ISSUE', depot, wood, 0.5, '2026-10-15', keeper));
    UPDATE production.production_order_component SET issued_quantity = issued_quantity + 0.5 WHERE production_order_id = work;
    INSERT INTO production.production_receipt (production_order_id, item_id, location_id, quantity, movement_id)
    VALUES (work, dining_table, depot, 1, pg_temp.move('PROD_RECEIPT', depot, dining_table, 1, '2026-10-20', keeper));
    UPDATE production.production_order SET received_quantity = received_quantity + 1, status = 'COMPLETED', actual_finish_date = '2026-10-20' WHERE production_order_id = work;
    INSERT INTO production.item_unit (item_id, production_order_id, serial_number) VALUES (dining_table, work, 'TEST-ALL');

    -- O2C: ship it to the wrong address, reverse that, then ship it properly
    moved := pg_temp.move('SALE_ISSUE', depot, dining_table, 1, '2026-10-21', keeper);
    INSERT INTO sales.shipment (order_line_id, item_id, location_id, quantity, movement_id) VALUES (sale_line, dining_table, depot, 1, moved);
    INSERT INTO inventory.stock_movement (movement_type, location_id, item_id, quantity, moved_on, recorded_by, reason, reverses_movement_id)
    VALUES ('REVERSAL_IN', depot, dining_table, 1, '2026-10-21', keeper, 'Wrong address', moved);
    INSERT INTO sales.shipment (order_line_id, item_id, location_id, quantity, movement_id)
    VALUES (sale_line, dining_table, depot, 1, pg_temp.move('SALE_ISSUE', depot, dining_table, 1, '2026-10-22', keeper)) RETURNING shipment_id INTO sent;
    UPDATE sales.sales_order_line SET shipped_quantity = shipped_quantity + 1 WHERE order_line_id = sale_line;
    UPDATE production.item_unit SET status = 'SHIPPED', shipment_id = sent WHERE item_id = dining_table;

    -- Invoice it with the wrong price, then credit and cancel that invoice
    INSERT INTO sales.customer_invoice (invoice_no, order_id, issued_on, due_on, subtotal_amount, tax_amount, issued_by)
    VALUES ('TEST-BAD', sale, '2026-10-22', '2026-11-21', 1000, 200, accountant) RETURNING invoice_id INTO invoice;
    INSERT INTO sales.customer_invoice_line (invoice_id, line_no, order_id, order_line_id, item_id, quantity, unit_price, tax_rate)
    VALUES (invoice, 1, sale, sale_line, dining_table, 1, 1000, 20);
    UPDATE sales.sales_order_line SET invoiced_quantity = invoiced_quantity + 1 WHERE order_line_id = sale_line;
    INSERT INTO sales.credit_note (credit_note_no, invoice_id, order_id, issued_on, reason, subtotal_amount, tax_amount, issued_by)
    VALUES ('TEST-ALL', invoice, sale, '2026-10-22', 'Wrong price', 1000, 200, accountant);
    UPDATE sales.customer_invoice SET credited_amount = credited_amount + 1200, status = 'CANCELLED' WHERE invoice_id = invoice;
    UPDATE sales.sales_order_line SET invoiced_quantity = invoiced_quantity - 1 WHERE order_line_id = sale_line;

    -- Issue the right invoice (10000 + 2000 tax) and take two payments
    INSERT INTO sales.customer_invoice (invoice_no, order_id, issued_on, due_on, subtotal_amount, tax_amount, issued_by)
    VALUES ('TEST-ALL', sale, '2026-10-22', '2026-11-21', 10000, 2000, accountant) RETURNING invoice_id INTO invoice;
    INSERT INTO sales.customer_invoice_line (invoice_id, line_no, order_id, order_line_id, item_id, quantity, unit_price, tax_rate)
    VALUES (invoice, 1, sale, sale_line, dining_table, 1, 10000, 20);
    UPDATE sales.sales_order_line SET invoiced_quantity = invoiced_quantity + 1 WHERE order_line_id = sale_line;
    INSERT INTO sales.customer_payment (payment_no, invoice_id, paid_on, amount, recorded_by)
    VALUES ('TEST-ALL-1', invoice, '2026-10-25', 5000, accountant), ('TEST-ALL-2', invoice, '2026-11-20', 7000, accountant);
    UPDATE sales.customer_invoice SET paid_amount = paid_amount + 12000 WHERE invoice_id = invoice;

    -- H2R: the seller leaves, and their order keeps their name
    UPDATE hr.employment SET left_on = '2026-11-30', leaving_reason = 'RESIGNED', status = 'TERMINATED' WHERE employee_id = seller;
    UPDATE hr.assignment SET ends_on = '2026-11-30' WHERE employment_id = (SELECT employment_id FROM hr.employment WHERE employee_id = seller);
    UPDATE core.employee SET is_active = FALSE WHERE employee_id = seller;

    IF (SELECT quantity_on_hand FROM inventory.stock_balance WHERE item_id = wood) <> 0.3
       OR (SELECT quantity_on_hand FROM inventory.stock_balance WHERE item_id = dining_table) <> 0
       OR (SELECT total_amount - paid_amount FROM purchasing.supplier_invoice WHERE invoice_id = bill) <> 0
       OR (SELECT total_amount - paid_amount FROM sales.customer_invoice WHERE invoice_id = invoice) <> 0
       OR (SELECT created_by FROM sales.sales_order WHERE order_id = sale) <> seller THEN
        RAISE EXCEPTION 'Wrong stock or balances at the end of the cycle';
    END IF;
END;
$$;

\ir consistency-checks.sql
DO $$ BEGIN RAISE NOTICE 'Full cycle test passed'; END $$;
ROLLBACK;
