-- psql -X -v ON_ERROR_STOP=1 -v week_start=2026-12-07 -f weekly_sales.sql
-- week_start is a Monday. Interval: [Monday, following Monday).
-- Order intake, not invoiced sales or cash collected. Amounts are tax-exclusive.
WITH week AS (
    SELECT :'week_start'::date AS starts_on,
           :'week_start'::date + 7 AS ends_before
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
SELECT ordered_on, order_no, currency_code, line_count, net_order_value,
       COUNT(*) OVER (PARTITION BY currency_code) AS currency_order_count,
       SUM(net_order_value) OVER (PARTITION BY currency_code) AS currency_week_net
FROM per_order
ORDER BY currency_code, ordered_on, order_id;
