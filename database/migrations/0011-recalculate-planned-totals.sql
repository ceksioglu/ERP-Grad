-- Recalculates two totals that older versions kept by older rules, so a database with data follows today's rules too:
-- a completed production order takes up its plan line at what it received (MFG-10), and a closed plan leaves on each
-- customer order line only what its production orders received (MFG-8). Both can only go down. Totals that are already
-- right, and new databases, stay as they are.
LOCK TABLE sales.sales_order_line, planning.production_plan, planning.production_plan_line, production.production_order
    IN SHARE ROW EXCLUSIVE MODE; -- nothing is planned, received or closed between reading and writing

UPDATE planning.production_plan_line AS line
SET assigned_quantity = total.actual
FROM (
    SELECT l.production_plan_line_id,
           COALESCE(SUM(CASE WHEN o.status = 'COMPLETED' THEN o.received_quantity ELSE o.planned_quantity END), 0) AS actual
    FROM planning.production_plan_line AS l
    LEFT JOIN production.production_order AS o
           ON o.production_plan_line_id = l.production_plan_line_id AND o.status <> 'CANCELLED'
    GROUP BY l.production_plan_line_id
) AS total
WHERE total.production_plan_line_id = line.production_plan_line_id AND line.assigned_quantity <> total.actual;

UPDATE sales.sales_order_line AS sale
SET planned_quantity = total.actual
FROM (
    SELECT s.order_line_id, COALESCE(SUM(CASE WHEN p.status = 'CLOSED' THEN made.quantity ELSE l.planned_quantity END), 0) AS actual
    FROM sales.sales_order_line AS s
    LEFT JOIN planning.production_plan_line AS l ON l.sales_order_line_id = s.order_line_id
    LEFT JOIN planning.production_plan AS p ON p.production_plan_id = l.production_plan_id
    LEFT JOIN LATERAL (
        SELECT COALESCE(SUM(o.received_quantity), 0) AS quantity
        FROM production.production_order AS o
        WHERE o.production_plan_line_id = l.production_plan_line_id
    ) AS made ON TRUE
    GROUP BY s.order_line_id
) AS total
WHERE total.order_line_id = sale.order_line_id AND sale.planned_quantity <> total.actual;
