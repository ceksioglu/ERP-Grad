-- Tests for 05-manufacturing.sql. Run with psql. Everything is rolled back.
BEGIN;
\ir helpers.sql

DO $$
DECLARE
    person INTEGER; department INTEGER; buyer INTEGER; store INTEGER;
    table_item INTEGER; leg INTEGER; desk INTEGER;
    sale INTEGER; sale_line INTEGER;
    table_bom INTEGER; new_bom INTEGER; desk_bom INTEGER; center INTEGER; table_routing INTEGER; desk_routing INTEGER; desk_step INTEGER;
    plan INTEGER; plan_line INTEGER; work INTEGER;
    movement INTEGER; desk_movement INTEGER; shipped INTEGER;
    bom_sql TEXT := 'INSERT INTO engineering.bom (item_id, revision, status, effective_from, effective_to, approved_by) VALUES (%s, ''X'', ''APPROVED'', %L, %L, %L)';
    plan_line_sql TEXT := 'INSERT INTO planning.production_plan_line (production_plan_id, line_no, item_id, sales_order_line_id, planned_quantity, planned_start_date, planned_finish_date) VALUES (%s, 9, %s, %L, %s, ''2026-11-01'', %L)';
    order_sql TEXT := 'INSERT INTO production.production_order (order_no, production_plan_line_id, item_id, bom_id, routing_id, planned_quantity, planned_start_date, planned_finish_date, responsible_employee_id) VALUES (''TEST-X'', %s, %s, %s, %s, 1, ''2026-11-01'', ''2026-11-02'', %s)';
    material_sql TEXT := 'INSERT INTO production.material_movement (production_order_id, component_item_id, location_id, quantity, movement_id) VALUES (%s, %s, %s, %s, %s)';
    receipt_sql TEXT := 'INSERT INTO production.production_receipt (production_order_id, item_id, location_id, quantity, movement_id) VALUES (%s, %s, %s, %s, %s)';
BEGIN
    INSERT INTO core.employee (employee_no, first_name, last_name) VALUES ('TEST-1', 'Test', 'Employee') RETURNING employee_id INTO person;
    INSERT INTO core.department (department_code, department_name) VALUES ('TEST-1', 'Test department') RETURNING department_id INTO department;
    INSERT INTO core.customer (customer_code, customer_name, customer_type) VALUES ('TEST-1', 'Test', 'INDIVIDUAL') RETURNING customer_id INTO buyer;
    INSERT INTO inventory.stock_location (location_code, location_name, location_type) VALUES ('TEST-STORE', 'Test', 'STORE') RETURNING location_id INTO store;
    INSERT INTO core.item (item_code, item_name, category_code, unit_code, is_manufacturable, is_sellable, is_serialized, list_price)
    VALUES ('TEST-TABLE', 'Table', 'FINISHED_GOOD', 'PIECE', TRUE, TRUE, TRUE, 9800) RETURNING item_id INTO table_item;
    INSERT INTO core.item (item_code, item_name, category_code, unit_code, is_manufacturable, is_sellable, list_price)
    VALUES ('TEST-DESK', 'Desk', 'FINISHED_GOOD', 'PIECE', TRUE, TRUE, 4950) RETURNING item_id INTO desk;
    INSERT INTO core.item (item_code, item_name, category_code, unit_code, is_consumable) VALUES ('TEST-LEG', 'Leg', 'SEMI_FINISHED', 'PIECE', TRUE) RETURNING item_id INTO leg;
    INSERT INTO sales.sales_order (order_no, customer_id, ordered_on, currency_code, created_by, status)
    VALUES ('TEST-1', buyer, '2026-10-01', 'TRY', person, 'CONFIRMED') RETURNING order_id INTO sale;
    INSERT INTO sales.sales_order_line (order_id, line_no, item_id, quantity, unit_price, tax_rate)
    VALUES (sale, 1, table_item, 1, 9800, 20) RETURNING order_line_id INTO sale_line;

    -- Engineering
    INSERT INTO engineering.bom (item_id, revision, status, effective_from, approved_by)
    VALUES (table_item, 'A', 'APPROVED', '2026-01-01', person) RETURNING bom_id INTO table_bom;
    INSERT INTO engineering.bom_line (bom_id, line_no, component_item_id, quantity_per) VALUES (table_bom, 1, leg, 4);
    INSERT INTO engineering.bom (item_id, revision, effective_from) VALUES (table_item, 'B', '2026-01-01') RETURNING bom_id INTO new_bom;
    PERFORM pg_temp.must_fail('approved_bom_no_overlap', format(bom_sql, table_item, '2026-06-01', NULL, person));
    PERFORM pg_temp.must_fail('approved_bom_has_approver', format(bom_sql, desk, '2026-06-01', NULL, NULL));
    INSERT INTO engineering.bom (item_id, revision, effective_from) VALUES (desk, 'A', '2026-01-01') RETURNING bom_id INTO desk_bom;
    INSERT INTO engineering.work_center (work_center_code, work_center_name, department_id, capacity_hours_per_day)
    VALUES ('TEST-1', 'Test', department, 8) RETURNING work_center_id INTO center;
    INSERT INTO engineering.routing (item_id, revision, status) VALUES (table_item, 'A', 'APPROVED') RETURNING routing_id INTO table_routing;
    INSERT INTO engineering.routing (item_id, revision, status) VALUES (desk, 'A', 'APPROVED') RETURNING routing_id INTO desk_routing;
    INSERT INTO engineering.routing_operation (routing_id, operation_no, operation_name, work_center_id, run_minutes_per_unit)
    VALUES (desk_routing, 10, 'Cut', center, 5) RETURNING routing_operation_id INTO desk_step;

    -- Planning
    INSERT INTO planning.production_plan (plan_no, plan_name, period_start, period_end, created_by)
    VALUES ('TEST-1', 'Test', '2026-11-01', '2026-11-30', person) RETURNING production_plan_id INTO plan;
    PERFORM pg_temp.must_fail('approved_plan_has_approver', format('UPDATE planning.production_plan SET status = ''APPROVED'' WHERE production_plan_id = %s', plan));
    PERFORM pg_temp.must_fail('plan_line_matches_sale', format(plan_line_sql, plan, desk, sale_line, 1, '2026-11-02'));
    PERFORM pg_temp.must_fail('production_plan_line_planned_quantity_check', format(plan_line_sql, plan, table_item, sale_line, '''NaN''', '2026-11-02'));
    PERFORM pg_temp.must_fail('plan_line_dates', format(plan_line_sql, plan, table_item, sale_line, 1, '2026-10-31'));
    INSERT INTO planning.production_plan_line (production_plan_id, line_no, item_id, sales_order_line_id, planned_quantity, planned_start_date, planned_finish_date)
    VALUES (plan, 1, table_item, sale_line, 1, '2026-11-01', '2026-11-10') RETURNING production_plan_line_id INTO plan_line;
    PERFORM pg_temp.must_fail('planned_within_ordered', format('UPDATE sales.sales_order_line SET planned_quantity = 2 WHERE order_line_id = %s', sale_line));

    -- Production orders
    PERFORM pg_temp.must_fail('order_matches_plan_line', format(order_sql, plan_line, desk, desk_bom, desk_routing, person));
    PERFORM pg_temp.must_fail('order_matches_routing', format(order_sql, plan_line, table_item, table_bom, desk_routing, person));
    INSERT INTO production.production_order (order_no, production_plan_line_id, item_id, bom_id, routing_id, planned_quantity, planned_start_date, planned_finish_date, responsible_employee_id)
    VALUES ('TEST-1', plan_line, table_item, table_bom, table_routing, 1, '2026-11-01', '2026-11-10', person) RETURNING production_order_id INTO work;
    UPDATE planning.production_plan_line SET assigned_quantity = 1 WHERE production_plan_line_id = plan_line;
    PERFORM pg_temp.must_fail('assigned_within_planned', format('UPDATE planning.production_plan_line SET planned_quantity = 0.5 WHERE production_plan_line_id = %s', plan_line));
    INSERT INTO production.production_order_component (production_order_id, bom_id, component_item_id, required_quantity) VALUES (work, table_bom, leg, 4);
    PERFORM pg_temp.must_fail('component_matches_bom', format('INSERT INTO production.production_order_component (production_order_id, bom_id, component_item_id, required_quantity) VALUES (%s, %s, %s, 1)', work, table_bom, desk));
    PERFORM pg_temp.must_fail('component_matches_order', format('UPDATE production.production_order SET bom_id = %s WHERE production_order_id = %s', new_bom, work));
    PERFORM pg_temp.must_fail('operation_matches_routing', format('INSERT INTO production.production_order_operation (production_order_id, routing_id, routing_operation_id, planned_setup_minutes, planned_run_minutes) VALUES (%s, %s, %s, 0, 0)', work, table_routing, desk_step));
    PERFORM pg_temp.must_fail('started_order_has_start', format('UPDATE production.production_order SET status = ''IN_PROGRESS'' WHERE production_order_id = %s', work));
    UPDATE production.production_order SET status = 'IN_PROGRESS', actual_start_date = '2026-11-01' WHERE production_order_id = work;
    PERFORM pg_temp.must_fail('completed_order_has_finish', format('UPDATE production.production_order SET status = ''COMPLETED'' WHERE production_order_id = %s', work));

    -- Materials
    INSERT INTO inventory.stock_movement (movement_type, location_id, item_id, quantity, moved_on, recorded_by)
    VALUES ('RECEIPT', store, desk, 1, '2026-11-01', person) RETURNING movement_id INTO desk_movement;
    INSERT INTO inventory.stock_movement (movement_type, location_id, item_id, quantity, moved_on, recorded_by) VALUES ('RECEIPT', store, leg, 10, '2026-11-01', person);
    INSERT INTO inventory.stock_movement (movement_type, location_id, item_id, quantity, moved_on, recorded_by)
    VALUES ('PROD_ISSUE', store, leg, 4, '2026-11-01', person) RETURNING movement_id INTO movement;
    PERFORM pg_temp.must_fail('material_matches_order', format(material_sql, work, desk, store, 1, desk_movement));
    PERFORM pg_temp.must_fail('material_matches_movement', format(material_sql, work, leg, store, 3, movement));
    INSERT INTO production.material_movement (production_order_id, component_item_id, location_id, quantity, movement_id) VALUES (work, leg, store, 4, movement);
    UPDATE production.production_order_component SET issued_quantity = 4 WHERE production_order_id = work;
    PERFORM pg_temp.must_fail('issued_within_required', format('UPDATE production.production_order_component SET issued_quantity = 5 WHERE production_order_id = %s', work));

    -- Finished goods
    INSERT INTO inventory.stock_movement (movement_type, location_id, item_id, quantity, moved_on, recorded_by)
    VALUES ('PROD_RECEIPT', store, table_item, 1, '2026-11-10', person) RETURNING movement_id INTO movement;
    PERFORM pg_temp.must_fail('receipt_matches_order', format(receipt_sql, work, desk, store, 1, desk_movement));
    INSERT INTO production.production_receipt (production_order_id, item_id, location_id, quantity, movement_id) VALUES (work, table_item, store, 1, movement);
    PERFORM pg_temp.must_fail('production_receipt_movement_id_key', format(receipt_sql, work, table_item, store, 1, movement));
    UPDATE production.production_order SET received_quantity = 1 WHERE production_order_id = work;
    PERFORM pg_temp.must_fail('received_within_planned', format('UPDATE production.production_order SET received_quantity = 2 WHERE production_order_id = %s', work));

    -- Ship the serialized table to the customer
    INSERT INTO production.item_unit (item_id, production_order_id, serial_number) VALUES (table_item, work, 'TEST-1');
    PERFORM pg_temp.must_fail('shipped_unit_has_shipment', 'UPDATE production.item_unit SET status = ''SHIPPED'' WHERE serial_number = ''TEST-1''');
    INSERT INTO inventory.stock_movement (movement_type, location_id, item_id, quantity, moved_on, recorded_by)
    VALUES ('SALE_ISSUE', store, table_item, 1, '2026-11-12', person) RETURNING movement_id INTO movement;
    INSERT INTO sales.shipment (order_line_id, item_id, location_id, quantity, movement_id) VALUES (sale_line, table_item, store, 1, movement) RETURNING shipment_id INTO shipped;
    UPDATE production.item_unit SET status = 'SHIPPED', shipment_id = shipped WHERE serial_number = 'TEST-1';

    PERFORM pg_temp.must_fail('posted_records_are_final', 'UPDATE production.material_movement SET quantity = 1');
    PERFORM pg_temp.must_fail('posted_records_are_final', 'DELETE FROM production.production_receipt');

    RAISE NOTICE 'Manufacturing tests passed';
END;
$$;

ROLLBACK;
