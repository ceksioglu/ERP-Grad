-- Production receipts report (Plan to Manufacture). One row per receipt of finished goods: what was received, into
-- which location, who inspected it, and how much of its order had been received with it. Latest day first.
--
-- Run it against the same database as the API (psql 16 or later, for \bind):
--   psql -v from= -v to= -v order_id= -v item_id= -v location_id= -f database/reports/p2m/production-receipts.sql
-- Pass every variable; leave one empty to drop that filter. from and to are days (YYYY-MM-DD), order_id is a
-- production order, item_id an item and location_id a stock location.
--
-- GET /api/production-receipts runs this same file, so the API and psql can't disagree. Everything before the \bind
-- line is the query. The API pages it in the order of row_no and adds the labels in the caller's language.
WITH receipt AS (
    -- Each receipt counts its order's receipts up to itself, by day and then in the order entered. The filters come
    -- after this, so a range of days leaves earlier receipts out of the list, not out of the count.
    SELECT r.production_receipt_id,
           m.moved_on AS received_on,
           r.production_order_id,
           r.item_id,
           r.location_id,
           r.quantity,
           r.inspected_by,
           r.notes,
           r.movement_id,
           sum(r.quantity) OVER (PARTITION BY r.production_order_id ORDER BY m.moved_on, r.production_receipt_id) AS received_so_far
    FROM production.production_receipt r
    JOIN inventory.stock_movement m ON m.movement_id = r.movement_id
)
SELECT row_number() OVER (ORDER BY receipt.received_on DESC, receipt.production_receipt_id DESC) AS row_no,
       receipt.production_receipt_id,
       receipt.received_on,
       made.production_order_id,
       made.order_no,
       made.status AS order_status,
       item.item_id,
       item.item_code,
       item.item_name,
       item.unit_code,
       place.location_id,
       place.location_code,
       place.location_name,
       receipt.quantity,
       made.planned_quantity,
       receipt.received_so_far,
       made.planned_quantity - receipt.received_so_far AS remaining,
       inspector.employee_id AS inspected_by_id,
       inspector.employee_no AS inspected_by_no,
       inspector.first_name || ' ' || inspector.last_name AS inspected_by_name,
       receipt.notes,
       receipt.movement_id
FROM receipt
JOIN production.production_order made ON made.production_order_id = receipt.production_order_id
JOIN core.item item ON item.item_id = receipt.item_id
JOIN inventory.stock_location place ON place.location_id = receipt.location_id
LEFT JOIN core.employee inspector ON inspector.employee_id = receipt.inspected_by
WHERE (nullif($1, '')::date IS NULL OR receipt.received_on >= nullif($1, '')::date)
  AND (nullif($2, '')::date IS NULL OR receipt.received_on <= nullif($2, '')::date)
  AND (nullif($3, '')::integer IS NULL OR receipt.production_order_id = nullif($3, '')::integer)
  AND (nullif($4, '')::integer IS NULL OR receipt.item_id = nullif($4, '')::integer)
  AND (nullif($5, '')::integer IS NULL OR receipt.location_id = nullif($5, '')::integer)
ORDER BY row_no
\bind :from :to :order_id :item_id :location_id
\g
