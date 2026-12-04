-- Run on a fresh database after p2p_schema.sql (works with or without p2p-inventory-bridge.sql).
-- Each case must be rejected by the intended rule; the script rolls back and leaves no data behind.
BEGIN;
DO $$
DECLARE
    po1 INTEGER; po4 INTEGER; po_t INTEGER; pol1 INTEGER; pol4 INTEGER; pol_t INTEGER; prl3 INTEGER;
    gr_t INTEGER; grl_t INTEGER; grl4 INTEGER; inv1 INTEGER; invl1 INTEGER; invl4 INTEGER;
    sup_ege INTEGER; sup_other INTEGER; emp INTEGER; loc INTEGER; item_mdf INTEGER; item_screws INTEGER;
    err TEXT;

BEGIN
    SELECT order_id INTO STRICT po1 FROM purchasing.purchase_order WHERE po_no = 'PO-2026-0001';
    SELECT order_id INTO STRICT po4 FROM purchasing.purchase_order WHERE po_no = 'PO-2026-0004';
    SELECT order_line_id INTO STRICT pol1 FROM purchasing.purchase_order_line WHERE order_id = po1;
    SELECT order_line_id INTO STRICT pol4 FROM purchasing.purchase_order_line WHERE order_id = po4 AND line_no = 1;
    SELECT l.requisition_line_id INTO STRICT prl3 FROM purchasing.purchase_requisition_line l
      JOIN purchasing.purchase_requisition r USING (requisition_id) WHERE r.requisition_no = 'PR-2026-0003';
    SELECT receipt_line_id INTO STRICT grl4 FROM purchasing.goods_receipt_line WHERE order_line_id = pol4;
    SELECT invoice_id INTO STRICT inv1 FROM purchasing.supplier_invoice WHERE invoice_no = 'FAT-KZY-2026-0101';
    SELECT invoice_line_id INTO STRICT invl1 FROM purchasing.supplier_invoice_line WHERE invoice_id = inv1;
    SELECT invoice_line_id INTO STRICT invl4 FROM purchasing.supplier_invoice_line WHERE order_line_id = pol4;
    SELECT supplier_id INTO STRICT sup_ege FROM public.supplier WHERE supplier_code = 'T-0003';
    SELECT supplier_id INTO STRICT sup_other FROM public.supplier WHERE supplier_code = 'T-0002';
    SELECT employee_id INTO STRICT emp FROM public.employee WHERE employee_no = 'E-0004';
    SELECT location_id INTO STRICT loc FROM inventory.stock_location WHERE location_code = 'WH-CENTRAL';
    SELECT item_id INTO STRICT item_mdf FROM public.item WHERE item_code = 'HM-0002';
    SELECT item_id INTO STRICT item_screws FROM public.item WHERE item_code = 'SM-0001';

    -- Setup: a second screws order from the same supplier, with an open (unposted) receipt
    INSERT INTO purchasing.purchase_order (po_no, supplier_id, order_date, expected_delivery_date, created_by)
    VALUES ('PO-TEST-0001', sup_ege, DATE '2026-11-20', DATE '2026-11-25', emp) RETURNING order_id INTO po_t;
    INSERT INTO purchasing.purchase_order_line (order_id, line_no, item_id, ordered_quantity, unit_price)
    VALUES (po_t, 1, item_screws, 5, 90) RETURNING order_line_id INTO pol_t;
    INSERT INTO purchasing.goods_receipt (receipt_no, order_id, supplier_id, location_id, delivery_note_no, received_by)
    VALUES ('GR-TEST-0001', po_t, sup_ege, loc, 'TEST', emp) RETURNING receipt_id INTO gr_t;
    INSERT INTO purchasing.goods_receipt_line (receipt_id, line_no, order_line_id, item_id, received_quantity, accepted_quantity)
    VALUES (gr_t, 1, pol_t, item_screws, 5, 5) RETURNING receipt_line_id INTO grl_t;

    -- 1. Receipt from a supplier other than the PO's supplier
    err := NULL;
    BEGIN
        INSERT INTO purchasing.goods_receipt (receipt_no, order_id, supplier_id, location_id, delivery_note_no, received_by)
        VALUES ('GR-TEST-1', po1, sup_other, loc, 'T1', emp);
    EXCEPTION WHEN OTHERS THEN err := SQLERRM; END;
    IF err IS NULL OR err NOT LIKE '%goods_receipt_order_id_supplier_id_fkey%' THEN
        RAISE EXCEPTION 'FAIL 1 (receipt supplier must match PO): %', coalesce(err, 'accepted'); END IF;

    -- 2. Invoice from a supplier other than the PO's supplier
    err := NULL;
    BEGIN
        INSERT INTO purchasing.supplier_invoice (invoice_no, supplier_id, order_id, invoice_date, due_date, subtotal_amount, tax_amount, total_amount, recorded_by)
        VALUES ('INV-TEST-2', sup_other, po1, DATE '2026-11-20', DATE '2026-12-20', 10, 2, 12, emp);
    EXCEPTION WHEN OTHERS THEN err := SQLERRM; END;
    IF err IS NULL OR err NOT LIKE '%supplier_invoice_order_id_supplier_id_fkey%' THEN
        RAISE EXCEPTION 'FAIL 2 (invoice supplier must match PO): %', coalesce(err, 'accepted'); END IF;

    -- 3. Receipt line pointing at a line of a different PO (same supplier and item)
    err := NULL;
    BEGIN
        INSERT INTO purchasing.goods_receipt_line (receipt_id, line_no, order_line_id, item_id, received_quantity, accepted_quantity)
        VALUES (gr_t, 2, pol4, item_screws, 1, 1);
    EXCEPTION WHEN OTHERS THEN err := SQLERRM; END;
    IF err IS NULL OR err NOT LIKE 'PO line % belongs to order %' THEN
        RAISE EXCEPTION 'FAIL 3 (receipt line must belong to the receipt''s PO): %', coalesce(err, 'accepted'); END IF;

    -- 4. Invoice line billing a receipt of a different PO line (same item)
    err := NULL;
    BEGIN
        UPDATE purchasing.supplier_invoice_line SET receipt_line_id = grl_t WHERE invoice_line_id = invl4;
    EXCEPTION WHEN OTHERS THEN err := SQLERRM; END;
    IF err IS NULL OR err NOT LIKE '%supplier_invoice_line_receipt_line_id_order_line_id_fkey%' THEN
        RAISE EXCEPTION 'FAIL 4 (billed receipt must be for the same PO line): %', coalesce(err, 'accepted'); END IF;

    -- 5. Three-way match mixing a receipt of another PO line
    err := NULL;
    BEGIN
        INSERT INTO purchasing.three_way_match (match_no, invoice_line_id, receipt_line_id, order_line_id, matched_by,
            ordered_quantity, received_quantity, billed_quantity, po_unit_price, invoice_unit_price, match_status)
        VALUES ('3WM-TEST-5', invl1, grl4, pol1, emp, 1, 1, 1, 1, 1, 'EXACT_MATCH');
    EXCEPTION WHEN OTHERS THEN err := SQLERRM; END;
    IF err IS NULL OR err NOT LIKE '%three_way_match_receipt_line_id_order_line_id_fkey%' THEN
        RAISE EXCEPTION 'FAIL 5 (3-way match lines must share one PO line): %', coalesce(err, 'accepted'); END IF;

    -- 6. PO line ordering a different item than its requisition line
    err := NULL;
    BEGIN
        INSERT INTO purchasing.purchase_order_line (order_id, line_no, requisition_line_id, item_id, ordered_quantity, unit_price)
        VALUES (po_t, 2, prl3, item_mdf, 1, 1);
    EXCEPTION WHEN OTHERS THEN err := SQLERRM; END;
    IF err IS NULL OR err NOT LIKE '%purchase_order_line_requisition_line_id_item_id_fkey%' THEN
        RAISE EXCEPTION 'FAIL 6 (PO item must match requisition item): %', coalesce(err, 'accepted'); END IF;

    -- 7. Invoice subtotal that differs from the sum of its lines (deferred check forced now)
    err := NULL;
    BEGIN
        UPDATE purchasing.supplier_invoice
           SET subtotal_amount = subtotal_amount + 1, total_amount = total_amount + 1
         WHERE invoice_id = inv1;
        SET CONSTRAINTS purchasing.trg_invoice_subtotal_header IMMEDIATE;
    EXCEPTION WHEN OTHERS THEN err := SQLERRM; END;
    SET CONSTRAINTS ALL DEFERRED;
    IF err IS NULL OR err NOT LIKE 'Invoice % subtotal % does not equal the sum of its lines %' THEN
        RAISE EXCEPTION 'FAIL 7 (invoice subtotal must equal its lines): %', coalesce(err, 'accepted'); END IF;

    RAISE NOTICE 'PASS: all 7 P2P integrity rules reject inconsistent documents';
END $$;
ROLLBACK;
