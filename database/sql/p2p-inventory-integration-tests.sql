-- Requires the complete schema, then p2p-inventory-bridge.sql. Rolls back all fixtures.
BEGIN;
DO $$
DECLARE vendor integer; actor integer; location integer; item integer; cust integer;
        po integer; pol integer; receipt integer; receipt_partial integer; empty_receipt integer;
        rolled_receipt integer; so integer; sol integer; rev integer; orig integer; n numeric;
BEGIN
    SELECT supplier_id INTO STRICT vendor FROM public.supplier WHERE supplier_code='T-0001';
    SELECT employee_id INTO STRICT actor FROM public.employee WHERE employee_no='E-0004';
    SELECT item_id INTO STRICT item FROM public.item WHERE item_code='HM-0002';
    SELECT customer_id INTO STRICT cust FROM public.customer WHERE customer_code='M-0001';
    INSERT INTO inventory.stock_location(location_code,location_name,location_type)
        VALUES ('P2P-TEST-WH','Integration warehouse','WAREHOUSE') RETURNING location_id INTO location;
    INSERT INTO purchasing.purchase_order(po_no,supplier_id,order_date,expected_delivery_date,created_by,status)
        VALUES ('P2P-TEST-PO',vendor,CURRENT_DATE,CURRENT_DATE,actor,'APPROVED') RETURNING order_id INTO po;
    INSERT INTO purchasing.purchase_order_line(order_id,line_no,item_id,ordered_quantity,unit_price)
        VALUES (po,1,item,30,1) RETURNING order_line_id INTO pol;
    INSERT INTO purchasing.goods_receipt(receipt_no,order_id,supplier_id,location_id,delivery_note_no,received_by,status)
        VALUES ('P2P-TEST-10',po,vendor,location,'TEST-10',actor,'INSPECTED') RETURNING receipt_id INTO receipt;
    INSERT INTO purchasing.goods_receipt_line(receipt_id,line_no,order_line_id,item_id,received_quantity,accepted_quantity)
        VALUES (receipt,1,pol,item,10,10);

    IF purchasing.post_goods_receipt(receipt) <> 1 THEN RAISE EXCEPTION 'Expected one posting'; END IF;
    IF purchasing.post_goods_receipt(receipt) <> 0 THEN RAISE EXCEPTION 'Retry duplicated receipt'; END IF;
    SELECT sum(inventory.signed_quantity(m.movement_type,m.quantity)),min(m.movement_id)
      INTO n,orig FROM inventory.inventory_movement m WHERE m.location_id=location AND m.item_id=item;
    IF n IS DISTINCT FROM 10 THEN RAISE EXCEPTION 'Expected +10, got %',n; END IF;

    INSERT INTO sales.sales_order(order_no,customer_id,ordered_on,currency_code,created_by)
        VALUES ('P2P-TEST-SO',cust,CURRENT_DATE,'TRY',actor) RETURNING order_id INTO so;
    INSERT INTO sales.sales_order_line(order_id,line_no,item_id,quantity,unit_price)
        VALUES (so,1,item,2,1) RETURNING order_line_id INTO sol;
    UPDATE sales.sales_order SET status='CONFIRMED' WHERE order_id=so;
    INSERT INTO inventory.inventory_movement(movement_no,movement_type,location_id,item_id,order_line_id,moved_on,quantity,recorded_by)
        VALUES ('P2P-TEST-ISSUE','SALE_ISSUE',location,item,sol,CURRENT_DATE,2,actor);
    SELECT sum(inventory.signed_quantity(m.movement_type,m.quantity)) INTO n
    FROM inventory.inventory_movement m WHERE m.location_id=location AND m.item_id=item;
    IF n IS DISTINCT FROM 8 THEN RAISE EXCEPTION 'Expected +8 after O2C shipment, got %',n; END IF;
    BEGIN
      PERFORM purchasing.reverse_receipt_stock(orig,CURRENT_DATE,actor,'Test over-reversal');
      RAISE EXCEPTION 'Negative stock reversal accepted';
    EXCEPTION WHEN check_violation THEN
      IF SQLERRM NOT LIKE 'Insufficient stock%' THEN RAISE; END IF;
    END;

    INSERT INTO purchasing.goods_receipt(receipt_no,order_id,supplier_id,location_id,delivery_note_no,received_by,status)
        VALUES ('P2P-TEST-PART',po,vendor,location,'TEST-PART',actor,'INSPECTED') RETURNING receipt_id INTO receipt_partial;
    INSERT INTO purchasing.goods_receipt_line(receipt_id,line_no,order_line_id,item_id,received_quantity,accepted_quantity,rejected_quantity,rejection_reason)
        VALUES (receipt_partial,1,pol,item,10,8,2,'Damaged');
    IF purchasing.post_goods_receipt(receipt_partial)<>1 THEN RAISE EXCEPTION 'Partial receipt not posted'; END IF;
    SELECT m.movement_id,m.quantity INTO STRICT orig,n
    FROM inventory.inventory_movement m JOIN purchasing.goods_receipt_line l ON l.receipt_line_id=m.p2p_receipt_line_id
    WHERE l.receipt_id=receipt_partial;
    IF n<>8 THEN RAISE EXCEPTION 'Rejected units reached stock'; END IF;
    rev := purchasing.reverse_receipt_stock(orig,CURRENT_DATE,actor,'Receipt correction');
    IF purchasing.reverse_receipt_stock(orig,CURRENT_DATE,actor,'Retry')<>rev THEN
        RAISE EXCEPTION 'Repeated reversal changed ledger'; END IF;

    INSERT INTO purchasing.goods_receipt(receipt_no,order_id,supplier_id,location_id,delivery_note_no,received_by,status)
        VALUES ('P2P-TEST-EMPTY',po,vendor,location,'TEST-EMPTY',actor,'INSPECTED') RETURNING receipt_id INTO empty_receipt;
    BEGIN
        PERFORM purchasing.post_goods_receipt(empty_receipt);
        RAISE EXCEPTION 'Empty receipt posted';
    EXCEPTION WHEN check_violation THEN
        IF SQLERRM<>'Receipt must have lines' THEN RAISE; END IF;
    END;
    BEGIN
        UPDATE purchasing.goods_receipt SET status='POSTED' WHERE receipt_id=empty_receipt;
        SET CONSTRAINTS purchasing.p2p_receipt_stock_complete IMMEDIATE;
        RAISE EXCEPTION 'Direct posting bypassed the ledger';
    EXCEPTION WHEN check_violation THEN
        IF SQLERRM NOT LIKE 'Use purchasing.post_goods_receipt%' THEN RAISE; END IF;
    END;
    IF NOT EXISTS(SELECT 1 FROM purchasing.goods_receipt WHERE receipt_id=empty_receipt AND status='INSPECTED') THEN
      RAISE EXCEPTION 'Failed posting changed receipt status';
    END IF;

    -- Fail deliberately after a valid first movement when the second item is inactive:
    -- the header and both ledger entries must roll back together.
    INSERT INTO purchasing.goods_receipt(receipt_no,order_id,supplier_id,location_id,delivery_note_no,received_by,status)
        VALUES ('P2P-TEST-ROLL',po,vendor,location,'TEST-ROLL',actor,'INSPECTED') RETURNING receipt_id INTO rolled_receipt;
    INSERT INTO purchasing.goods_receipt_line(receipt_id,line_no,order_line_id,item_id,received_quantity,accepted_quantity)
        VALUES (rolled_receipt,1,pol,item,1,1);
    DECLARE extra_item integer; extra_pol integer;
    BEGIN
      SELECT item_id INTO STRICT extra_item FROM public.item WHERE item_code='BL-0001';
      INSERT INTO purchasing.purchase_order_line(order_id,line_no,item_id,ordered_quantity,unit_price)
        VALUES (po,2,extra_item,5,1) RETURNING order_line_id INTO extra_pol;
      INSERT INTO purchasing.goods_receipt_line(receipt_id,line_no,order_line_id,item_id,received_quantity,accepted_quantity)
        VALUES (rolled_receipt,2,extra_pol,extra_item,1,1);
      UPDATE public.item SET is_active=false WHERE item_id=extra_item;
      BEGIN
        PERFORM purchasing.post_goods_receipt(rolled_receipt);
        RAISE EXCEPTION 'Expected invalid stock line';
      EXCEPTION WHEN check_violation THEN
        IF SQLERRM NOT LIKE 'P2P stock entry must match%' THEN RAISE; END IF;
      END;
      IF EXISTS (SELECT 1 FROM inventory.inventory_movement m JOIN purchasing.goods_receipt_line l
                 ON l.receipt_line_id=m.p2p_receipt_line_id WHERE l.receipt_id=rolled_receipt)
         OR (SELECT status FROM purchasing.goods_receipt WHERE receipt_id=rolled_receipt)<>'INSPECTED' THEN
        RAISE EXCEPTION 'Failure did not rollback the header and all stock entries'; END IF;
    END;
    RAISE NOTICE 'PASS: +10 once, -2 sale, 8 remain; rejects excluded; reversal works once; failed posting is atomic';
END $$;
SET CONSTRAINTS ALL IMMEDIATE;
ROLLBACK;
