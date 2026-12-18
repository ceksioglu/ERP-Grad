-- Weekly production report (Plan to Manufacture). For one week, Monday to Sunday, one row per item: what production
-- orders planned to finish that week, next to what was received from production that week.
--   planned_quantity   orders whose planned finish is in the week, cancelled ones left out.
--   received_quantity  receipts dated in the week, whichever week their order was planned to finish in.
--   difference         received minus planned: below zero, less was made than planned.
-- An item with only one of the two still gets a row: planned but nothing received is the case to look at.
--
-- Run it against the same database as the API (psql 16 or later, for \bind):
--   psql -v week_start=2026-12-14 -f database/reports/p2m/weekly-production.sql
-- week_start must be a Monday (YYYY-MM-DD); any other day stops the report.
--
-- GET /api/weekly-production runs this same file, so the API and psql can't disagree. Everything before the \bind
-- line is the query. The API pages it in the order of row_no and adds the labels in the caller's language.
WITH week AS (
    -- A day other than Monday is refused instead of quietly reporting a week that starts midweek.
    SELECT d AS starts_on, d + 7 AS ends_before
    FROM (SELECT CASE WHEN extract(isodow FROM $1::date) = 1 THEN $1::date
                      ELSE ('week_start must be a Monday, not ' || to_char($1::date, 'FMDay YYYY-MM-DD'))::date END AS d) day
),
planned AS (
    SELECT o.item_id, count(*) AS orders_due, sum(o.planned_quantity) AS planned_quantity
    FROM production.production_order o
    CROSS JOIN week w
    WHERE o.status <> 'CANCELLED' AND o.planned_finish_date >= w.starts_on AND o.planned_finish_date < w.ends_before
    GROUP BY o.item_id
),
received AS (
    SELECT r.item_id, count(*) AS receipts, sum(r.quantity) AS received_quantity
    FROM production.production_receipt r
    JOIN inventory.stock_movement m ON m.movement_id = r.movement_id
    CROSS JOIN week w
    WHERE m.moved_on >= w.starts_on AND m.moved_on < w.ends_before
    GROUP BY r.item_id
)
SELECT row_number() OVER (ORDER BY item.item_code) AS row_no,
       item.item_id,
       item.item_code,
       item.item_name,
       item.unit_code,
       coalesce(planned.orders_due, 0) AS orders_due,
       coalesce(planned.planned_quantity, 0) AS planned_quantity,
       coalesce(received.receipts, 0) AS receipts,
       coalesce(received.received_quantity, 0) AS received_quantity,
       coalesce(received.received_quantity, 0) - coalesce(planned.planned_quantity, 0) AS difference
FROM planned
FULL JOIN received ON received.item_id = planned.item_id
JOIN core.item item ON item.item_id = coalesce(planned.item_id, received.item_id)
ORDER BY row_no
\bind :week_start
\g
