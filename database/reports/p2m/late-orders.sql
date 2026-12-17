-- Late production orders report (Plan to Manufacture). One row per production order that is late, in one of two kinds:
--   OVERDUE        planned, released or in progress, and its planned finish has passed: days late counts to today.
--   FINISHED_LATE  completed after its planned finish: days late counts to the day it was completed.
-- Finished means made and received into stock, not delivered to the customer. Cancelled orders are left out.
-- Most days late first.
--
-- Run it against the same database as the API (psql 16 or later, for \bind):
--   psql -v today= -v kind= -v item_id= -v responsible_id= -v from= -v to= -f database/reports/p2m/late-orders.sql
-- Pass every variable; leave one empty to drop that filter. today is the day to count from (empty: the database's
-- current_date). kind is OVERDUE or FINISHED_LATE. item_id is an item, responsible_id the responsible employee.
-- from and to are days (YYYY-MM-DD) that the planned finish falls between.
--
-- GET /api/production-orders/late runs this same file, with today from the API's clock. Left empty here, today is the
-- database's date instead, which can be another day: to compare psql with the API, pass the API's date as today and the
-- same filters, against the same database. Everything before the \bind line is the query. The API pages it in the order
-- of row_no and adds the labels in the caller's language.
WITH settings AS (
    SELECT coalesce(nullif($1, '')::date, current_date) AS today,
           -- Any other kind stops the report, instead of quietly listing nothing.
           CASE WHEN nullif($2, '') IS NULL OR $2 IN ('OVERDUE', 'FINISHED_LATE') THEN nullif($2, '')
                ELSE ('kind must be OVERDUE or FINISHED_LATE, not ' || $2)::integer::text END AS kind
),
late AS (
    SELECT o.*,
           CASE WHEN o.status = 'COMPLETED' THEN 'FINISHED_LATE' ELSE 'OVERDUE' END AS kind,
           CASE WHEN o.status = 'COMPLETED' THEN o.actual_finish_date - o.planned_finish_date
                ELSE s.today - o.planned_finish_date END AS days_late
    FROM production.production_order o
    CROSS JOIN settings s
    WHERE (o.status IN ('PLANNED', 'RELEASED', 'IN_PROGRESS') AND o.planned_finish_date < s.today)
       OR (o.status = 'COMPLETED' AND o.actual_finish_date > o.planned_finish_date)
)
SELECT row_number() OVER (ORDER BY late.days_late DESC, late.planned_finish_date, late.order_no) AS row_no,
       late.kind,
       late.days_late,
       late.production_order_id,
       late.order_no,
       late.status,
       item.item_id,
       item.item_code,
       item.item_name,
       item.unit_code,
       late.planned_quantity,
       late.received_quantity,
       late.planned_start_date,
       late.planned_finish_date,
       late.actual_start_date,
       late.actual_finish_date,
       responsible.employee_id AS responsible_id,
       responsible.employee_no AS responsible_no,
       responsible.first_name || ' ' || responsible.last_name AS responsible_name
FROM late
CROSS JOIN settings s
JOIN core.item item ON item.item_id = late.item_id
JOIN core.employee responsible ON responsible.employee_id = late.responsible_employee_id
WHERE (s.kind IS NULL OR late.kind = s.kind)
  AND (nullif($3, '')::integer IS NULL OR late.item_id = nullif($3, '')::integer)
  AND (nullif($4, '')::integer IS NULL OR late.responsible_employee_id = nullif($4, '')::integer)
  AND (nullif($5, '')::date IS NULL OR late.planned_finish_date >= nullif($5, '')::date)
  AND (nullif($6, '')::date IS NULL OR late.planned_finish_date <= nullif($6, '')::date)
ORDER BY row_no
\bind :today :kind :item_id :responsible_id :from :to
\g
