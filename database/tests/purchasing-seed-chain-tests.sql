-- Regression for the two-line purchase chain affected by legacy PR #9.
-- Requires the standard sample data from database/install.sql. Read-only.
\set ON_ERROR_STOP on
BEGIN READ ONLY;
DO $$
DECLARE
    actual jsonb;
BEGIN
    SELECT jsonb_agg(jsonb_build_array(rl.line_no, item.item_code, rl.accepted_quantity,
                                     il.quantity, il.unit_price, m.quantity, a.billed_quantity)
                     ORDER BY il.line_no)
    INTO actual
    FROM purchasing.supplier_invoice i
    JOIN purchasing.supplier_invoice_line il USING (invoice_id)
    JOIN purchasing.goods_receipt_line rl
      ON rl.receipt_line_id = il.receipt_line_id AND rl.order_id = i.order_id
    JOIN purchasing.goods_receipt gr
      ON gr.receipt_id = rl.receipt_id AND gr.order_id = i.order_id
    JOIN purchasing.purchase_order po
      ON po.order_id = i.order_id AND po.supplier_id = i.supplier_id
    JOIN core.supplier sup ON sup.supplier_id = po.supplier_id
    JOIN purchasing.purchase_order_line ol
      ON ol.order_line_id = rl.order_line_id AND ol.order_id = po.order_id
    JOIN purchasing.purchase_requisition_line ql
      ON ql.requisition_line_id = ol.requisition_line_id AND ql.item_id = ol.item_id
    JOIN purchasing.purchase_requisition q USING (requisition_id)
    JOIN core.item item ON item.item_id = ol.item_id
    JOIN inventory.stock_movement m ON m.movement_id = rl.movement_id
      AND m.item_id = rl.item_id AND m.location_id = rl.location_id AND m.movement_type = 'RECEIPT'
    JOIN purchasing.v_three_way_match_audit a ON a.invoice_id = i.invoice_id
      AND a.order_id = po.order_id AND a.receipt_id = gr.receipt_id
      AND a.receipt_line_id = rl.receipt_line_id AND NOT a.has_price_variance
    WHERE q.requisition_no = 'PR-2026-0004' AND po.order_no = 'PO-2026-0004'
      AND gr.receipt_no = 'GR-2026-0004' AND i.invoice_no = 'FAT-EGE-2026-0401'
      AND sup.supplier_code = 'T-0003' AND i.currency_code = 'TRY'
      AND i.subtotal_amount = 15000 AND i.tax_amount = 3000 AND i.total_amount = 18000
      AND ol.line_no = ql.line_no AND rl.line_no = ol.line_no AND il.line_no = rl.line_no;
    IF actual IS DISTINCT FROM '[[1,"SM-0001",100,100,90,100,100],[2,"SM-0002",30,30,200,30,30]]'::jsonb THEN
        RAISE EXCEPTION 'Two-line seeded purchasing chain did not reconcile: %', actual;
    END IF;
    RAISE NOTICE 'PASS: seeded two-line requisition, order, receipt, stock and invoice reconcile to TRY 18000';
END;
$$;
ROLLBACK;
