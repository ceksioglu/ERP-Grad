\set ON_ERROR_STOP on
BEGIN;
DO $$
DECLARE
  emp integer; vendor integer; other_vendor integer; item integer; wh integer;
  po integer; other_po integer; pol integer; gr integer; movement integer; grl integer; rejected integer;
  first_id integer; second_id integer; row_match record; lines jsonb; single_line jsonb; v text;
BEGIN
  INSERT INTO core.employee(employee_no,first_name,last_name) VALUES ('PURINV-T','Test','Employee') RETURNING employee_id INTO emp;
  INSERT INTO core.supplier(supplier_code,supplier_name) VALUES ('PURINV-T','Test Supplier') RETURNING supplier_id INTO vendor;
  INSERT INTO core.supplier(supplier_code,supplier_name) VALUES ('PURINV-X','Wrong Supplier') RETURNING supplier_id INTO other_vendor;
  INSERT INTO core.item(item_code,item_name,category_code,unit_code,is_purchasable)
  VALUES ('PURINV-T','Test item','RAW_MATERIAL','PIECE',true) RETURNING item_id INTO item;
  INSERT INTO inventory.stock_location(location_code,location_name,location_type)
  VALUES ('PURINV-T','Test Warehouse','WAREHOUSE') RETURNING location_id INTO wh;
  INSERT INTO purchasing.purchase_order(order_no,supplier_id,ordered_on,expected_on,payment_terms_days,currency_code,created_by,approved_by,status)
  VALUES ('PURINV-T',vendor,'2026-12-01','2026-12-02',30,'TRY',emp,emp,'CLOSED') RETURNING order_id INTO po;
  INSERT INTO purchasing.purchase_order(order_no,supplier_id,ordered_on,expected_on,payment_terms_days,currency_code,created_by,approved_by,status)
  VALUES ('PURINV-X',vendor,'2026-12-01','2026-12-02',30,'TRY',emp,emp,'SENT') RETURNING order_id INTO other_po;
  INSERT INTO purchasing.purchase_order_line(order_id,line_no,item_id,quantity,unit_price,received_quantity)
  VALUES (po,1,item,5,10.02,3) RETURNING order_line_id INTO pol;
  INSERT INTO purchasing.goods_receipt(receipt_no,order_id,location_id,delivery_note_no,received_on,received_by)
  VALUES ('PURINV-T',po,wh,'DN-T','2026-12-02',emp) RETURNING receipt_id INTO gr;
  INSERT INTO inventory.stock_movement(movement_type,location_id,item_id,quantity,moved_on,recorded_by)
  VALUES ('RECEIPT',wh,item,3,'2026-12-02',emp) RETURNING movement_id INTO movement;
  INSERT INTO purchasing.goods_receipt_line(receipt_id,line_no,order_id,order_line_id,item_id,location_id,accepted_quantity,movement_id)
  VALUES (gr,1,po,pol,item,wh,3,movement) RETURNING receipt_line_id INTO grl;
  INSERT INTO purchasing.goods_receipt_line(receipt_id,line_no,order_id,order_line_id,item_id,location_id,accepted_quantity,rejected_quantity,rejection_reason)
  VALUES (gr,2,po,pol,item,wh,0,2,'Damaged') RETURNING receipt_line_id INTO rejected;

  lines=jsonb_build_array(jsonb_build_object('receipt_line_id',grl,'quantity',1.005,'unit_price',10.01,'tax_rate',18,'total',999),
                          jsonb_build_object('receipt_line_id',grl,'quantity',1.005,'unit_price',10.03,'tax_rate',18,'total',999));
  first_id=purchasing.record_supplier_invoice('PURINV-T',po,vendor,'TRY','2026-12-03','2027-01-02',emp,lines);
  IF NOT EXISTS (SELECT 1 FROM purchasing.supplier_invoice WHERE invoice_id=first_id AND
        subtotal_amount=20.14 AND tax_amount=3.62 AND total_amount=23.76 AND status='RECEIVED' AND paid_amount=0)
     OR (SELECT array_agg(unit_price ORDER BY line_no) FROM purchasing.supplier_invoice_line WHERE invoice_id=first_id)
         IS DISTINCT FROM ARRAY[10.01,10.03]::numeric[] THEN
    RAISE EXCEPTION 'wrong totals, line ordering or invoice status';
  END IF;
  SELECT * INTO STRICT row_match FROM purchasing.v_three_way_match_audit WHERE invoice_id=first_id;
  IF (row_match.order_id,row_match.receipt_id,row_match.receipt_line_id,row_match.ordered_quantity,
      row_match.accepted_quantity,row_match.billed_quantity,row_match.quantity_variance,row_match.amount_variance,
      row_match.min_unit_price_variance,row_match.max_unit_price_variance,row_match.has_price_variance)
      IS DISTINCT FROM (po,gr,grl,5::numeric,3::numeric,2.01::numeric,-0.99::numeric,-9.92::numeric,
                        -0.01::numeric,0.01::numeric,true) THEN
    RAISE EXCEPTION 'incorrect three-way match: %',row_match;
  END IF;
  RAISE NOTICE 'PASS: rounded lines yield net 20.14, tax 3.62, total 23.76; one audit row, price and quantity variances visible';

  single_line=jsonb_build_array(jsonb_build_object('receipt_line_id',grl,'quantity',0.990,'unit_price',10.02,'tax_rate',0));
  FOR v IN SELECT unnest(ARRAY['supplier','currency','wrong_receipt','rejected','overbill','empty','duplicate','precision']) LOOP
    BEGIN
      PERFORM purchasing.record_supplier_invoice(
       CASE WHEN v='duplicate' THEN 'PURINV-T' ELSE 'PUR-INVOICE-BAD' END,
       CASE WHEN v='wrong_receipt' THEN other_po ELSE po END,
       CASE WHEN v='supplier' THEN other_vendor ELSE vendor END,
       CASE WHEN v='currency' THEN 'USD' ELSE 'TRY' END,
       '2026-12-03','2027-01-02',emp,
       CASE v WHEN 'overbill' THEN lines WHEN 'empty' THEN '[]'::jsonb
       WHEN 'precision' THEN jsonb_set(single_line,'{0,quantity}','0.9915')
       WHEN 'rejected' THEN jsonb_set(single_line,'{0,receipt_line_id}',to_jsonb(rejected))
       ELSE single_line END);
      RAISE EXCEPTION 'invalid invoice accepted: %',v;
    EXCEPTION WHEN SQLSTATE '23503' OR SQLSTATE '23514' OR SQLSTATE '23505' OR SQLSTATE '22023' THEN
      IF (v IN ('supplier','currency','wrong_receipt') AND SQLSTATE<>'23503') OR
         (v IN ('overbill','rejected') AND SQLSTATE<>'23514') OR
         (v IN ('empty','precision') AND SQLSTATE<>'22023') OR
         (v='duplicate' AND SQLSTATE<>'23505') THEN
        RAISE;
      END IF;
    END;
  END LOOP;
  IF (SELECT count(*) FROM purchasing.supplier_invoice WHERE order_id IN (po,other_po))<>1 OR
     (SELECT billed_quantity FROM purchasing.goods_receipt_line WHERE receipt_line_id=grl)<>2.010 THEN
    RAISE EXCEPTION 'failed invoice mutated state';
  END IF;
  second_id=purchasing.record_supplier_invoice('PURINV-T2',po,vendor,'TRY','2026-12-03','2027-01-02',emp,single_line);
  IF (SELECT billed_quantity FROM purchasing.goods_receipt_line WHERE receipt_line_id=grl)<>3 OR
     (SELECT count(*) FROM purchasing.v_three_way_match_audit WHERE receipt_line_id=grl)<>2 OR
     NOT EXISTS (SELECT 1 FROM purchasing.v_three_way_match_audit WHERE invoice_id=second_id AND billed_quantity=.990 AND NOT has_price_variance) OR
     NOT EXISTS (SELECT 1 FROM inventory.stock_balance WHERE item_id=item AND location_id=wh AND quantity_on_hand=3) THEN
    RAISE EXCEPTION 'split billing exaggerated receipt or modified inventory';
  END IF;
  RAISE NOTICE 'PASS: wrong supplier/currency/order, rejected goods, excess quantity, empty invoice, duplicate number and excess precision wrote no invoice; split bill preserved stock';
END;
$$;
ROLLBACK;
