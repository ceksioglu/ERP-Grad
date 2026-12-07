-- Tests for 01-core.sql and 02-inventory.sql. Run with psql. Everything is rolled back.
BEGIN;
\ir helpers.sql

CREATE FUNCTION pg_temp.move(type TEXT, location INTEGER, item INTEGER, qty NUMERIC, why TEXT DEFAULT NULL, reverses INTEGER DEFAULT NULL)
RETURNS INTEGER LANGUAGE sql AS $$
    INSERT INTO inventory.stock_movement
        (movement_type, location_id, item_id, quantity, moved_on, recorded_by, reason, reverses_movement_id)
    SELECT type, location, item, qty, CURRENT_DATE, employee_id, why, reverses
    FROM core.employee WHERE employee_no = 'TEST-1'
    RETURNING movement_id;
$$;

DO $$
DECLARE
    item INTEGER;
    store INTEGER;
    depot INTEGER;
    received INTEGER;
    sent INTEGER;
    issued INTEGER;
    undone INTEGER;
    arrived INTEGER;
    item_sql TEXT := 'INSERT INTO core.item (item_code, item_name, category_code, unit_code, is_purchasable, standard_cost) VALUES (''TEST-X'', ''x'', %L, %L, %L, %L)';
BEGIN
    INSERT INTO core.employee (employee_no, first_name, last_name) VALUES ('TEST-1', 'Test', 'Employee');
    INSERT INTO core.item (item_code, item_name, category_code, unit_code, is_purchasable)
    VALUES ('TEST-1', 'Test item', 'COMPONENT', 'PIECE', TRUE) RETURNING item_id INTO item;
    INSERT INTO inventory.stock_location (location_code, location_name, location_type)
    VALUES ('TEST-STORE', 'Test store', 'STORE') RETURNING location_id INTO store;
    INSERT INTO inventory.stock_location (location_code, location_name, location_type)
    VALUES ('TEST-DEPOT', 'Test depot', 'WAREHOUSE') RETURNING location_id INTO depot;
    INSERT INTO core.customer (customer_code, customer_name, customer_type, tax_number)
    VALUES ('TEST-1', 'Test', 'CORPORATE', '99999999999');

    -- Master data
    PERFORM pg_temp.must_fail('item_has_role', format(item_sql, 'COMPONENT', 'PIECE', FALSE, 1));
    PERFORM pg_temp.must_fail('item_standard_cost_check', format(item_sql, 'COMPONENT', 'PIECE', TRUE, 'NaN'));
    PERFORM pg_temp.must_fail('item_unit_code_fkey', format(item_sql, 'COMPONENT', 'ADET', TRUE, 1));
    PERFORM pg_temp.must_fail('item_category_code_fkey', format(item_sql, 'MAMUL', 'PIECE', TRUE, 1));
    PERFORM pg_temp.must_fail('customer_tax_number_key',
        'INSERT INTO core.customer (customer_code, customer_name, customer_type, tax_number) VALUES (''TEST-2'', ''x'', ''CORPORATE'', ''99999999999'')');

    -- Stock can't go negative
    received := pg_temp.move('RECEIPT', depot, item, 10);
    issued := pg_temp.move('SALE_ISSUE', depot, item, 4);
    PERFORM pg_temp.must_fail('stock_not_negative', format('SELECT pg_temp.move(''SALE_ISSUE'', %s, %s, 6.001)', depot, item));
    PERFORM pg_temp.must_fail('stock_not_negative', format('SELECT pg_temp.move(''SALE_ISSUE'', %s, %s, 1)', store, item));
    PERFORM pg_temp.must_fail('stock_movement_quantity_check', format('SELECT pg_temp.move(''RECEIPT'', %s, %s, 0)', depot, item));
    PERFORM pg_temp.must_fail('stock_movement_quantity_check', format('SELECT pg_temp.move(''RECEIPT'', %s, %s, ''NaN'')', depot, item));
    PERFORM pg_temp.must_fail('movement_type_has_direction', format('SELECT pg_temp.move(''UNKNOWN'', %s, %s, 1)', depot, item));

    -- Transfers move the same item and quantity to another location
    sent := pg_temp.move('TRANSFER_OUT', depot, item, 2);
    arrived := pg_temp.move('TRANSFER_IN', store, item, 2);
    PERFORM pg_temp.must_fail('transfer_matches_out', format(
        'INSERT INTO inventory.stock_transfer (item_id, quantity, from_location_id, to_location_id, out_movement_id, in_movement_id) VALUES (%s, 2, %s, %s, %s, %s)',
        item, depot, store, received, arrived));
    -- Same locations and quantity, but the movements are swapped
    PERFORM pg_temp.must_fail('transfer_matches_out', format(
        'INSERT INTO inventory.stock_transfer (item_id, quantity, from_location_id, to_location_id, out_movement_id, in_movement_id) VALUES (%s, 2, %s, %s, %s, %s)',
        item, store, depot, arrived, sent));
    PERFORM pg_temp.must_fail('transfer_changes_location', format(
        'INSERT INTO inventory.stock_transfer (item_id, quantity, from_location_id, to_location_id, out_movement_id, in_movement_id) VALUES (%s, 2, %s, %s, %s, %s)',
        item, depot, depot, sent, arrived));
    INSERT INTO inventory.stock_transfer (item_id, quantity, from_location_id, to_location_id, out_movement_id, in_movement_id)
    VALUES (item, 2, depot, store, sent, arrived);

    -- Adjustments and reversals
    PERFORM pg_temp.must_fail('correction_has_reason', format('SELECT pg_temp.move(''ADJUSTMENT_IN'', %s, %s, 1)', depot, item));
    PERFORM pg_temp.move('ADJUSTMENT_IN', depot, item, 6, 'Count');
    PERFORM pg_temp.must_fail('reversal_has_original', format('SELECT pg_temp.move(''REVERSAL_OUT'', %s, %s, 10, ''Mistake'')', depot, item));
    PERFORM pg_temp.must_fail('reversal_matches_original', format('SELECT pg_temp.move(''REVERSAL_OUT'', %s, %s, 9, ''Mistake'', %s)', depot, item, received));
    -- REVERSAL_OUT undoes stock that came in, so it can't undo a sale a second time
    PERFORM pg_temp.must_fail('reversal_matches_original', format('SELECT pg_temp.move(''REVERSAL_OUT'', %s, %s, 4, ''Mistake'', %s)', depot, item, issued));
    undone := pg_temp.move('REVERSAL_OUT', depot, item, 10, 'Mistake', received);
    PERFORM pg_temp.must_fail('stock_movement_reverses_movement_id_key', format('SELECT pg_temp.move(''REVERSAL_IN'', %s, %s, 10, ''Mistake'', %s)', depot, item, received));
    PERFORM pg_temp.must_fail('reversal_matches_original', format('SELECT pg_temp.move(''REVERSAL_IN'', %s, %s, 10, ''Mistake'', %s)', depot, item, undone));

    IF (SELECT array_agg(quantity_on_hand ORDER BY location_id) FROM inventory.stock_balance WHERE item_id = item) IS DISTINCT FROM ARRAY[2, 0]::NUMERIC[] THEN
        RAISE EXCEPTION 'Wrong balances after all movements';
    END IF;

    -- Posted records are final
    PERFORM pg_temp.must_fail('posted_records_are_final', 'DELETE FROM inventory.stock_transfer');
    PERFORM pg_temp.must_fail('posted_records_are_final', 'UPDATE inventory.stock_movement SET quantity = 1');
    PERFORM pg_temp.must_fail('posted_records_are_final', 'DELETE FROM inventory.stock_movement');
    PERFORM pg_temp.must_fail('posted_records_are_final', 'TRUNCATE inventory.stock_movement CASCADE');
    PERFORM pg_temp.must_fail('posted_records_are_final', format('INSERT INTO inventory.stock_balance VALUES (%s, %s, 5)', store, item));
    PERFORM pg_temp.must_fail('posted_records_are_final', 'UPDATE inventory.stock_balance SET quantity_on_hand = 100');
    PERFORM pg_temp.must_fail('posted_records_are_final', 'DELETE FROM inventory.stock_balance');
    PERFORM pg_temp.must_fail('posted_records_are_final', 'TRUNCATE inventory.stock_balance');
    PERFORM pg_temp.must_fail('posted_records_are_final', 'UPDATE inventory.movement_type SET direction = -direction');

    RAISE NOTICE 'Core and inventory tests passed';
END;
$$;

ROLLBACK;
