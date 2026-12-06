\set ON_ERROR_STOP on
SELECT current_database() IN ('erp_grad_pr6_integrated_demo','erp_grad_pr6_integrated_verify') AS permitted \gset
\if :permitted
\else
    \warn Supplier invoice fixture must use the isolated demo.
    SELECT 1 / 0;
\endif
BEGIN;
DO $$
DECLARE actor integer; vendor integer; item integer; depot integer; po integer; pol integer;
        gr integer; move_id integer; seq integer; accepted numeric;
BEGIN
 SELECT employee_id INTO STRICT actor FROM core.employee WHERE employee_no='E-0006';
 SELECT supplier_id INTO STRICT vendor FROM core.supplier WHERE supplier_code='T-0005';
 SELECT item_id INTO STRICT item FROM core.item WHERE item_code='BL-0002';
 SELECT location_id INTO STRICT depot FROM inventory.stock_location WHERE location_code='WH-BURSA';
 INSERT INTO purchasing.purchase_order(order_no,supplier_id,ordered_on,expected_on,payment_terms_days,currency_code,status,created_by,approved_by)
 VALUES ('PO-INV-UI-101',vendor,'2026-12-01','2026-12-02',30,'TRY','SENT',actor,actor) RETURNING order_id INTO po;
 INSERT INTO purchasing.purchase_order_line(order_id,line_no,item_id,quantity,unit_price,received_quantity)
 VALUES (po,1,item,8,100,5) RETURNING order_line_id INTO pol;
 FOR seq IN 1..2 LOOP
  accepted=4-seq;
  INSERT INTO purchasing.goods_receipt(receipt_no,order_id,location_id,delivery_note_no,received_on,received_by)
  VALUES ('GR-INV-UI-10'||seq,po,depot,'DN-INV-UI-10'||seq,'2026-12-02',actor) RETURNING receipt_id INTO gr;
  INSERT INTO inventory.stock_movement(movement_type,location_id,item_id,quantity,moved_on,recorded_by)
  VALUES ('RECEIPT',depot,item,accepted,'2026-12-02',actor) RETURNING movement_id INTO move_id;
  INSERT INTO purchasing.goods_receipt_line(receipt_id,line_no,order_id,order_line_id,item_id,location_id,accepted_quantity,movement_id)
  VALUES (gr,1,po,pol,item,depot,accepted,move_id);
 END LOOP;
END;
$$;
COMMIT;
