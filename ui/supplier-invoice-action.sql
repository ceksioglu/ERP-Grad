\set ON_ERROR_STOP on
SELECT current_database() IN ('erp_grad_pr6_integrated_demo','erp_grad_pr6_integrated_verify') AS permitted \gset
\if :permitted
\else
 SELECT 1 / 0;
\endif
BEGIN;
-- Receipt facts, supplier, currency and demo actor come from the database, never the browser.
SELECT purchasing.record_supplier_invoice(
 :'invoice_no', o.order_id, o.supplier_id, o.currency_code, :'issued_on'::date, :'due_on'::date, e.employee_id,
 jsonb_build_array(jsonb_build_object('receipt_line_id',r.receipt_line_id,'quantity',:'quantity'::numeric,
 'unit_price',:'unit_price'::numeric,'tax_rate',:'tax_rate'::numeric))
) AS invoice_id
FROM purchasing.goods_receipt_line r JOIN purchasing.goods_receipt g ON g.receipt_id=r.receipt_id
JOIN purchasing.purchase_order o ON o.order_id=r.order_id
JOIN core.employee e ON e.employee_no='E-0006'
WHERE r.receipt_line_id=:'receipt_line_id'::integer AND r.movement_id IS NOT NULL
\gset
SELECT json_build_object(
 'invoice_id',i.invoice_id,'invoice_no',i.invoice_no,'status',i.status,'subtotal',i.subtotal_amount::text,'tax',i.tax_amount::text,
 'total',i.total_amount::text,'currency',i.currency_code,'order_no',a.order_no,'receipt_no',a.receipt_no,
 'ordered',a.ordered_quantity::text,'accepted',a.accepted_quantity::text,'billed',a.billed_quantity::text,
 'quantity_variance',a.quantity_variance::text,'price_variance',a.max_unit_price_variance::text,
 'amount_variance',a.amount_variance::text)
FROM purchasing.supplier_invoice i JOIN purchasing.v_three_way_match_audit a USING(invoice_id)
WHERE i.invoice_id=:invoice_id;
COMMIT;
