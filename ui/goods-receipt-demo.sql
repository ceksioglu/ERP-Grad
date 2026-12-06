-- Extra synthetic purchase orders for the Goods Receipt screen (ui/goods-receipt.html).
-- Two APPROVED orders appear in the dropdown. The DRAFT and CANCELLED orders must not.
\set ON_ERROR_STOP on
SELECT current_database() IN ('erp_grad_pr6_stock_demo','erp_grad_pr6_stock_verify', 'erp_grad_pr6_integrated_demo', 'erp_grad_pr6_integrated_verify') AS safe_database \gset
\if :safe_database
\else
  \warn Refusing to install outside an isolated PR6 demo database.
  SELECT 1 / 0;
\endif
BEGIN;
WITH actor AS (SELECT employee_id FROM core.employee WHERE employee_no='E-0004'),
orders(order_no,supplier_code,status,days_ago) AS (VALUES
  ('GR-DEMO-PO-1','T-0002','APPROVED',3),
  ('GR-DEMO-PO-2','T-0003','APPROVED',1),
  ('GR-DEMO-PO-DRAFT','T-0002','DRAFT',1),
  ('GR-DEMO-PO-CANCELLED','T-0006','CANCELLED',2)),
header AS (
  INSERT INTO purchasing.purchase_order
    (order_no,supplier_id,ordered_on,expected_on,payment_terms_days,currency_code,status,created_by,approved_by)
  SELECT o.order_no,s.supplier_id,CURRENT_DATE-o.days_ago,CURRENT_DATE+7,30,'TRY',o.status,a.employee_id,
         CASE WHEN o.status='APPROVED' THEN a.employee_id END
  FROM orders o JOIN core.supplier s ON s.supplier_code=o.supplier_code CROSS JOIN actor a
  RETURNING order_id,order_no),
lines(order_no,line_no,item_code,quantity,unit_price) AS (VALUES
  ('GR-DEMO-PO-1',1,'HM-0002',20,1250),
  ('GR-DEMO-PO-1',2,'SM-0002',40,180),
  ('GR-DEMO-PO-2',1,'BL-0001',200,35),
  ('GR-DEMO-PO-DRAFT',1,'HM-0002',5,1250),
  ('GR-DEMO-PO-CANCELLED',1,'BL-0001',50,35))
INSERT INTO purchasing.purchase_order_line(order_id,line_no,item_id,quantity,unit_price)
SELECT h.order_id,l.line_no,i.item_id,l.quantity,l.unit_price
FROM lines l JOIN header h USING(order_no) JOIN core.item i ON i.item_code=l.item_code;
COMMIT;
