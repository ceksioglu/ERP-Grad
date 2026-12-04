-- Backend entry point for a single accepted purchase-order line; no database functions installed.
-- Start a dedicated psql invocation with -X -qAt. Supply variables documented in README.md.
\set ON_ERROR_STOP on
BEGIN ISOLATION LEVEL READ COMMITTED;

-- Take the parent lock in its own statement. A waiting call then sees the latest order,
-- line totals and receipt number, rather than the snapshot from before the wait.
WITH locked AS MATERIALIZED (
    SELECT order_id FROM purchasing.purchase_order
    WHERE order_id = :'order_id'::integer FOR UPDATE
)
SELECT count(*) AS locked_order FROM locked
\gset

WITH input AS MATERIALIZED (
    SELECT :'order_id'::integer AS order_id, :'order_line_id'::integer AS order_line_id,
           :'location_id'::integer AS location_id, :'received_by'::integer AS received_by,
           :'received_on'::date AS received_on, :'receipt_no'::text AS receipt_no,
           :'delivery_note_no'::text AS delivery_note_no,
           :'accepted_quantity'::numeric AS qty
), context AS MATERIALIZED (
    SELECT i.*, po.status, po.ordered_on, pol.item_id,
           pol.quantity - pol.received_quantity AS remaining,
           u.allows_fractions, r.receipt_id AS previous_id,
           (r.order_id = i.order_id AND r.location_id = i.location_id
            AND r.received_by = i.received_by AND r.received_on = i.received_on
            AND r.delivery_note_no = i.delivery_note_no
            AND old.order_line_id = i.order_line_id AND old.accepted_quantity = i.qty
            AND old.rejected_quantity = 0
            AND (SELECT count(*) FROM purchasing.goods_receipt_line
                 WHERE receipt_id = r.receipt_id) = 1) AS same_receipt
    FROM input i
    LEFT JOIN purchasing.purchase_order po ON po.order_id=i.order_id
    LEFT JOIN purchasing.purchase_order_line pol
      ON pol.order_line_id=i.order_line_id AND pol.order_id=i.order_id
    LEFT JOIN core.item it ON it.item_id=pol.item_id
    LEFT JOIN core.unit_of_measure u ON u.unit_code=it.unit_code
    LEFT JOIN purchasing.goods_receipt r ON r.receipt_no=i.receipt_no
    LEFT JOIN purchasing.goods_receipt_line old ON old.receipt_id=r.receipt_id AND old.line_no=1
), checked AS MATERIALIZED (
    SELECT c.*, CASE
        WHEN status IS NULL THEN 'order_not_found'
        WHEN previous_id IS NOT NULL AND same_receipt IS NOT TRUE THEN 'receipt_number_conflict'
        WHEN previous_id IS NOT NULL THEN NULL
        WHEN status NOT IN ('APPROVED','SENT') THEN 'purchase_order_not_open'
        WHEN received_on < ordered_on OR received_on > CURRENT_DATE THEN 'receipt_date_out_of_range'
        WHEN item_id IS NULL THEN 'order_line_mismatch'
        WHEN qty IN ('NaN'::numeric, 'Infinity'::numeric, '-Infinity'::numeric)
             OR qty <= 0 OR qty <> round(qty,3)
             OR (NOT allows_fractions AND qty <> trunc(qty)) THEN 'invalid_quantity'
        WHEN qty > remaining THEN 'quantity_exceeds_remaining'
        WHEN btrim(receipt_no) = '' OR length(receipt_no) > 24
          OR btrim(delivery_note_no) = '' OR length(delivery_note_no) > 50 THEN 'invalid_receipt_reference'
    END AS problem
    FROM context c
), new_receipt AS (
    INSERT INTO purchasing.goods_receipt
        (receipt_no,order_id,location_id,delivery_note_no,received_on,received_by)
    SELECT receipt_no,order_id,location_id,delivery_note_no,received_on,received_by
    FROM checked WHERE problem IS NULL AND previous_id IS NULL
    ON CONFLICT (receipt_no) DO NOTHING RETURNING receipt_id
), movement AS (
    INSERT INTO inventory.stock_movement
        (movement_type,location_id,item_id,quantity,moved_on,recorded_by)
    SELECT 'RECEIPT',location_id,item_id,qty,received_on,received_by
    FROM checked CROSS JOIN new_receipt RETURNING movement_id
), receipt_line AS (
    INSERT INTO purchasing.goods_receipt_line
        (receipt_id,line_no,order_id,order_line_id,item_id,location_id,accepted_quantity,movement_id)
    SELECT receipt_id,1,order_id,order_line_id,item_id,location_id,qty,movement_id
    FROM checked CROSS JOIN new_receipt CROSS JOIN movement RETURNING receipt_id,order_line_id
), totals AS (
    UPDATE purchasing.purchase_order_line pol
    SET received_quantity=pol.received_quantity+c.qty
    FROM checked c CROSS JOIN receipt_line rl
    WHERE pol.order_line_id=rl.order_line_id RETURNING rl.receipt_id
)
SELECT CASE
    WHEN problem IS NOT NULL THEN json_build_object('status','error','reason',problem)
    WHEN previous_id IS NOT NULL THEN json_build_object('status','already_posted','receipt_id',previous_id)
    WHEN totals.receipt_id IS NOT NULL THEN json_build_object('status','posted','receipt_id',totals.receipt_id)
    ELSE json_build_object('status','error','reason','receipt_number_conflict')
END AS result
FROM checked LEFT JOIN totals ON TRUE
\gset
COMMIT;
\echo :result
