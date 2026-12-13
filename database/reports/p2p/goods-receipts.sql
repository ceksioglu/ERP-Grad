-- Goods receipt report (Purchase to Pay). One row per receipt line: what arrived, what passed inspection, the stock
-- movement it posted, and how much has since been billed and returned. Newest receipt first.
--
-- Run it against the same database as the API (PostgreSQL 16 or later, for \bind):
--   psql -v from= -v to= -v receipt_id=42 -f database/reports/p2p/goods-receipts.sql
-- Leave a variable empty to drop that filter: from and to are days (YYYY-MM-DD), receipt_id is one receipt.
--
-- The API runs this same file for GET /api/goods-receipts/report and the goods receipt screen, so the report in the
-- demo and the one from psql can't drift apart. Everything up to the \bind line is the query.
SELECT gr.receipt_id,
       gr.receipt_no,
       gr.received_on,
       po.order_no,
       po.status                         AS order_status,
       s.supplier_code,
       s.supplier_name,
       loc.location_code,
       gr.delivery_note_no,
       grl.line_no,
       i.item_code,
       i.item_name,
       grl.accepted_quantity,
       grl.rejected_quantity,
       grl.rejection_reason,
       grl.movement_id,
       coalesce(sm.quantity, 0)          AS stock_quantity_posted,
       grl.billed_quantity,
       grl.returned_quantity,
       rb.employee_no                    AS received_by,
       ib.employee_no                    AS inspected_by
FROM purchasing.goods_receipt AS gr
JOIN purchasing.goods_receipt_line AS grl ON grl.receipt_id = gr.receipt_id
JOIN purchasing.purchase_order AS po ON po.order_id = gr.order_id
JOIN core.supplier AS s ON s.supplier_id = po.supplier_id
JOIN inventory.stock_location AS loc ON loc.location_id = gr.location_id
JOIN core.item AS i ON i.item_id = grl.item_id
JOIN core.employee AS rb ON rb.employee_id = gr.received_by
LEFT JOIN core.employee AS ib ON ib.employee_id = gr.inspected_by
LEFT JOIN inventory.stock_movement AS sm ON sm.movement_id = grl.movement_id
WHERE (nullif($1, '')::date IS NULL OR gr.received_on >= nullif($1, '')::date)
  AND (nullif($2, '')::date IS NULL OR gr.received_on <= nullif($2, '')::date)
  AND (nullif($3, '')::integer IS NULL OR gr.receipt_id = nullif($3, '')::integer)
ORDER BY gr.receipt_id DESC, grl.line_no
LIMIT 500
\bind :from :to :receipt_id
\g
