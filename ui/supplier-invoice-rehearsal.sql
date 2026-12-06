-- One synthetic, unapproved invoice ready for a clean demo or rehearsal.
\set ON_ERROR_STOP on
SELECT current_database() IN ('erp_grad_pr6_integrated_demo','erp_grad_pr6_integrated_verify')
       AND inet_server_addr() IS NULL AS permitted \gset
\if :permitted
\else
  \warn Rehearsal data is for the isolated local demo only.
  SELECT 1 / 0;
\endif
BEGIN;
DO $$
DECLARE actor integer; vendor integer; item integer; depot integer;
        po integer; pol integer; receipt integer; receipt_line integer; movement integer;
BEGIN
 SELECT employee_id INTO STRICT actor FROM core.employee WHERE employee_no='E-0006';
 SELECT supplier_id INTO STRICT vendor FROM core.supplier WHERE supplier_code='T-0005';
 SELECT item_id INTO STRICT item FROM core.item WHERE item_code='BL-0002';
 SELECT location_id INTO STRICT depot FROM inventory.stock_location WHERE location_code='WH-BURSA';
 INSERT INTO purchasing.purchase_order(order_no,supplier_id,ordered_on,expected_on,payment_terms_days,currency_code,status,created_by,approved_by)
 VALUES ('PO-JURY-126',vendor,'2026-12-01','2026-12-02',30,'TRY','SENT',actor,actor)
 RETURNING order_id INTO po;
 INSERT INTO purchasing.purchase_order_line(order_id,line_no,item_id,quantity,unit_price,received_quantity)
 VALUES (po,1,item,1,105,1) RETURNING order_line_id INTO pol;
 INSERT INTO purchasing.goods_receipt(receipt_no,order_id,location_id,delivery_note_no,received_on,received_by)
 VALUES ('GR-JURY-126',po,depot,'DN-JURY-126','2026-12-02',actor) RETURNING receipt_id INTO receipt;
 INSERT INTO inventory.stock_movement(movement_type,location_id,item_id,quantity,moved_on,recorded_by)
 VALUES ('RECEIPT',depot,item,1,'2026-12-02',actor) RETURNING movement_id INTO movement;
 INSERT INTO purchasing.goods_receipt_line(receipt_id,line_no,order_id,order_line_id,item_id,location_id,accepted_quantity,movement_id)
 VALUES (receipt,1,po,pol,item,depot,1,movement) RETURNING receipt_line_id INTO receipt_line;
 PERFORM purchasing.record_supplier_invoice(
   'PUR-JURY-126',po,vendor,'TRY','2026-12-03','2027-01-02',actor,
   jsonb_build_array(jsonb_build_object('receipt_line_id',receipt_line,'quantity',1,'unit_price',105,'tax_rate',20)));
END;
$$;
COMMIT;
