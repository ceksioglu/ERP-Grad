\set ON_ERROR_STOP on
SELECT current_database() IN ('erp_grad_pr6_stock_demo','erp_grad_pr6_stock_verify', 'erp_grad_pr6_integrated_demo', 'erp_grad_pr6_integrated_verify') AS safe_database \gset
\if :safe_database
\else
  \warn Refusing to install outside an isolated PR6 stock demo database.
  SELECT 1 / 0;
\endif
BEGIN;
CREATE SCHEMA demo_stock;
CREATE TABLE demo_stock.scenario (
  only_row boolean PRIMARY KEY DEFAULT true CHECK (only_row),
  po_line integer NOT NULL REFERENCES purchasing.purchase_order_line,
  sale_line integer NOT NULL REFERENCES sales.sales_order_line,
  warehouse integer NOT NULL REFERENCES inventory.stock_location,
  actor integer NOT NULL REFERENCES core.employee,
  receive_date date NOT NULL,
  receipt_no varchar(24) NOT NULL UNIQUE,
  delivery_note_no varchar(50) NOT NULL
);
DO $$
DECLARE w integer; e integer; p integer; pl integer; s integer; sl integer; i integer;
BEGIN
  SELECT item_id INTO STRICT i FROM core.item WHERE item_code='HM-0002';
  SELECT employee_id INTO STRICT e FROM core.employee WHERE employee_no='E-0004';
  INSERT INTO inventory.stock_location(location_code,location_name,location_type)
  VALUES ('PR6-DEMO-WH','Isolated demo warehouse','WAREHOUSE') RETURNING location_id INTO w;
  INSERT INTO purchasing.purchase_order(order_no,supplier_id,ordered_on,expected_on,payment_terms_days,currency_code,status,created_by,approved_by)
  SELECT 'PR6-DEMO-PO',supplier_id,CURRENT_DATE,CURRENT_DATE,30,'TRY','APPROVED',e,e
  FROM core.supplier WHERE supplier_code='T-0001' RETURNING order_id INTO p;
  INSERT INTO purchasing.purchase_order_line(order_id,line_no,item_id,quantity,unit_price)
  VALUES (p,1,i,8,1250) RETURNING order_line_id INTO pl;
  INSERT INTO sales.sales_order(order_no,customer_id,ordered_on,currency_code,status,created_by)
  SELECT 'PR6-DEMO-SO',customer_id,CURRENT_DATE,'TRY','CONFIRMED',e
  FROM core.customer WHERE customer_code='M-0001' RETURNING order_id INTO s;
  INSERT INTO sales.sales_order_line(order_id,line_no,item_id,quantity,unit_price,tax_rate)
  VALUES (s,1,i,5,1650,20) RETURNING order_line_id INTO sl;
  INSERT INTO demo_stock.scenario(po_line,sale_line,warehouse,actor,receive_date,receipt_no,delivery_note_no)
  VALUES (pl,sl,w,e,CURRENT_DATE,'PR6-DEMO-GR','PR6-DEMO-DN');
END $$;
CREATE VIEW demo_stock.status AS
SELECT p.order_no AS po_no, p.status AS po_status, o.order_no AS sale_no, o.status AS sale_status,
       pl.quantity AS ordered, sl.quantity AS requested,
       pl.received_quantity, sl.shipped_quantity,
       p.order_id, d.po_line, d.warehouse AS location_id, d.actor AS received_by,
       d.receive_date AS received_on, d.receipt_no, d.delivery_note_no,
       i.item_code, CASE WHEN i.unit_code='PIECE' THEN 'units' ELSE i.unit_code END AS unit_of_measure,
       w.location_name,w.location_code,COALESCE(b.quantity_on_hand,0) AS balance,
       EXISTS (SELECT FROM purchasing.goods_receipt r JOIN purchasing.goods_receipt_line rl USING(receipt_id)
               WHERE r.receipt_no=d.receipt_no AND rl.order_line_id=d.po_line AND rl.accepted_quantity>0) AS received,
       EXISTS (SELECT FROM sales.shipment sh WHERE sh.order_line_id=d.sale_line AND sh.location_id=d.warehouse) AS shipped,
       COALESCE((
         SELECT jsonb_agg(jsonb_build_object('ref','MOV-'||m.movement_id,'qty',m.quantity*t.direction,'day',m.moved_on)
                          ORDER BY m.movement_id)
         FROM inventory.stock_movement m JOIN inventory.movement_type t USING(movement_type)
         WHERE m.location_id=d.warehouse AND m.item_id=i.item_id
       ),'[]'::jsonb) AS movements
FROM demo_stock.scenario d
JOIN purchasing.purchase_order_line pl ON pl.order_line_id=d.po_line
JOIN purchasing.purchase_order p ON p.order_id=pl.order_id
JOIN sales.sales_order_line sl ON sl.order_line_id=d.sale_line
JOIN sales.sales_order o ON o.order_id=sl.order_id
JOIN inventory.stock_location w ON w.location_id=d.warehouse
JOIN core.item i ON i.item_id=pl.item_id
LEFT JOIN inventory.stock_balance b ON b.location_id=w.location_id AND b.item_id=i.item_id;
COMMIT;
