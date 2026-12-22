-- psql -X -v ON_ERROR_STOP=1 -v week_start=2026-12-07 -f weekly_sales.sql
-- Explicit dates must be Mondays in YYYY-MM-DD, 2000 through 2099.
-- If omitted, use the current Istanbul week. The API runs the same query between the marker and the bind line.
-- Order intake, not invoiced sales or cash collected. Amounts are tax-exclusive.
\set ON_ERROR_STOP on
\if :{?week_start}
\else
SELECT to_char(date_trunc('week', CURRENT_TIMESTAMP AT TIME ZONE 'Europe/Istanbul'), 'YYYY-MM-DD')
       AS week_start
\gset
\endif

-- Validate syntax before any date cast. Separate statements prevent constant
-- folding an invalid date, and \gset keeps both checks out of report CSV.
SELECT :'week_start' ~ '^20[0-9]{2}-[0-9]{2}-[0-9]{2}$'
       AND pg_input_is_valid(:'week_start', 'date') AS valid_date
\gset
\if :valid_date
SELECT EXTRACT(ISODOW FROM :'week_start'::date) = 1 AS valid_week_start
\gset
\else
\set valid_week_start false
\endif
\if :valid_week_start
\else
DO $$ BEGIN
    RAISE EXCEPTION 'Select a Monday between 2000 and 2099 in YYYY-MM-DD format'
        USING ERRCODE = '22023';
END $$;
\endif

-- BEGIN SHARED QUERY
WITH week AS (
    SELECT $1::date AS starts_on,
           $1::date + 7 AS ends_before
),
per_order AS (
    SELECT o.order_id, o.order_no, o.ordered_on, o.currency_code,
           COUNT(l.order_line_id)::integer AS line_count,
           SUM(ROUND(l.quantity * l.unit_price, 2)) AS net_order_value
    FROM sales.sales_order o
    JOIN sales.sales_order_line l ON l.order_id = o.order_id
    CROSS JOIN week w
    WHERE o.status = 'CONFIRMED'
      AND o.ordered_on >= w.starts_on
      AND o.ordered_on < w.ends_before
    GROUP BY o.order_id, o.order_no, o.ordered_on, o.currency_code
)
SELECT to_char(ordered_on, 'YYYY-MM-DD') AS ordered_on, order_no, currency_code, line_count, net_order_value,
       COUNT(*) OVER (PARTITION BY currency_code) AS currency_order_count,
       SUM(net_order_value) OVER (PARTITION BY currency_code) AS currency_week_net
FROM per_order
ORDER BY currency_code, per_order.ordered_on, order_id
\bind :week_start
\g
