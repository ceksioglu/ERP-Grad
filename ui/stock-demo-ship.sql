\set ON_ERROR_STOP on
BEGIN;
SET LOCAL statement_timeout='3500ms';
SELECT l.order_id FROM demo_stock.scenario d JOIN sales.sales_order_line l ON l.order_line_id=d.sale_line
JOIN sales.sales_order h USING(order_id) FOR UPDATE OF h \gset
SELECT l.order_line_id FROM demo_stock.scenario d JOIN sales.sales_order_line l ON l.order_line_id=d.sale_line
FOR UPDATE OF l \gset
SELECT st.shipped AS ran, st.received,
       st.sale_status='CONFIRMED' AND h.ordered_on<=CURRENT_DATE AS ready,
       st.shipped_quantity=0 AND st.balance>=st.requested AS enough
FROM demo_stock.status st JOIN sales.sales_order_line l ON l.order_line_id=:order_line_id
JOIN sales.sales_order h ON h.order_id=l.order_id
\gset
\if :ran
  SELECT json_build_object('status','already_shipped');
\elif :received
  \if :ready
    \if :enough
      WITH fixture AS (
        SELECT l.order_line_id,l.item_id,l.quantity,d.warehouse,d.actor
        FROM demo_stock.scenario d JOIN sales.sales_order_line l ON l.order_line_id=d.sale_line
      ), move AS (
        INSERT INTO inventory.stock_movement(movement_type,location_id,item_id,quantity,moved_on,recorded_by)
        SELECT 'SALE_ISSUE',warehouse,item_id,quantity,CURRENT_DATE,actor FROM fixture
        RETURNING movement_id,location_id,item_id,quantity
      ), ship AS (
        INSERT INTO sales.shipment(order_line_id,item_id,location_id,quantity,movement_id)
        SELECT f.order_line_id,m.item_id,m.location_id,m.quantity,m.movement_id FROM fixture f CROSS JOIN move m
        RETURNING order_line_id,quantity
      )
      UPDATE sales.sales_order_line l SET shipped_quantity=l.shipped_quantity+ship.quantity
      FROM ship WHERE l.order_line_id=ship.order_line_id;
      SELECT json_build_object('status','shipped');
    \else
      SELECT json_build_object('status','insufficient_stock_or_quantity');
    \endif
  \else
    SELECT json_build_object('status','sale_not_confirmed');
  \endif
\else
  SELECT json_build_object('status','receive_first');
\endif
COMMIT;
