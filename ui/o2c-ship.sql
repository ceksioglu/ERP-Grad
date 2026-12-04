-- Application-invoked transaction. Values arrive as quoted psql parameters.
\set ON_ERROR_STOP on
BEGIN;
SELECT current_database() IN ('erp_grad_pr6_o2c_demo','erp_grad_pr6_o2c_verify', 'erp_grad_pr6_integrated_demo', 'erp_grad_pr6_integrated_verify') AS allowed \gset
\if :allowed
SELECT pg_advisory_xact_lock(hashtextextended('demo-o2c:'|| :'request_token'::uuid::text,0)) AS locked \gset
SELECT EXISTS(SELECT FROM demo_o2c.requests WHERE token=:'request_token'::uuid) AS seen \gset
\if :seen
SELECT CASE WHEN (line_id,location_id,qty)=(:'line_key'::int,:'warehouse_key'::int,:'quantity'::numeric)
 THEN json_build_object('result','already_shipped','reference','O2CUI-'||movement_id)
 ELSE json_build_object('result','token_conflict') END
FROM demo_o2c.requests WHERE token=:'request_token'::uuid;
\else
-- Lock the order before checking mutable status and remaining quantity. Lock the line too.
SELECT bool_or(a.order_open) AS order_open, max(a.item_id) AS selected_item, max(a.remaining) AS remaining FROM (
SELECT so.status='CONFIRMED' AND so.ordered_on<=current_date AS order_open,
       l.item_id, l.quantity-l.shipped_quantity AS remaining
FROM sales.sales_order_line l JOIN sales.sales_order so USING(order_id)
JOIN demo_o2c.orders d USING(order_id)
WHERE l.order_line_id=:'line_key'::int
FOR UPDATE OF so,l) a \gset
SELECT EXISTS(SELECT FROM demo_o2c.warehouses WHERE location_id=:'warehouse_key'::int) AS warehouse_ok \gset
\if :{?selected_item}
\if :warehouse_ok
\if :order_open
SELECT CASE WHEN :'quantity'::numeric<=0 THEN 'invalid_quantity'
 WHEN :'quantity'::numeric>:'remaining'::numeric THEN 'exceeds_order'
 WHEN :'quantity'::numeric>coalesce((SELECT quantity_on_hand FROM inventory.stock_balance
 WHERE location_id=:'warehouse_key'::int AND item_id=:'selected_item'::int),0) THEN 'low_stock'
 WHEN NOT EXISTS(SELECT FROM core.employee e JOIN hr.employment h USING(employee_id)
   WHERE e.employee_no='E-0004' AND e.is_active AND h.status='ACTIVE'
   AND h.hired_on<=current_date AND (h.left_on IS NULL OR h.left_on>=current_date)) THEN 'invalid_selection'
 ELSE 'ready' END AS outcome \gset
SELECT :'outcome'='ready' AS can_ship \gset
\if :can_ship
-- Stock trigger is authoritative under concurrent submissions on other orders.
WITH move AS (
  INSERT INTO inventory.stock_movement(movement_type,location_id,item_id,quantity,moved_on,recorded_by)
  SELECT 'SALE_ISSUE',:'warehouse_key'::int,:'selected_item'::int,:'quantity'::numeric,CURRENT_DATE,employee_id
  FROM core.employee WHERE employee_no='E-0004'
  RETURNING movement_id,location_id,item_id,quantity
), shipment AS (
  INSERT INTO sales.shipment(order_line_id,item_id,location_id,quantity,movement_id)
  SELECT :'line_key'::int,item_id,location_id,quantity,movement_id FROM move RETURNING movement_id
)
INSERT INTO demo_o2c.requests(token,line_id,location_id,qty,movement_id)
SELECT :'request_token'::uuid,:'line_key'::int,:'warehouse_key'::int,:'quantity'::numeric,movement_id FROM shipment
RETURNING movement_id AS completed_movement \gset
UPDATE sales.sales_order_line SET shipped_quantity=shipped_quantity+:'quantity'::numeric
WHERE order_line_id=:'line_key'::int;
SELECT json_build_object('result','shipped','reference','O2CUI-'||:'completed_movement');
\else
SELECT json_build_object('result',:'outcome');
\endif
\else
SELECT json_build_object('result','invalid_selection');
\endif
\else
SELECT json_build_object('result','invalid_selection');
\endif
\else
SELECT json_build_object('result','invalid_selection');
\endif
\endif
COMMIT;
\else
ROLLBACK;
SELECT json_build_object('result','forbidden');
\endif
