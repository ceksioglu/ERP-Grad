-- Keep all writes and the replay ledger in the same application-managed transaction.
\set ON_ERROR_STOP on
BEGIN;
SELECT current_database() IN ('erp_grad_pr6_o2c_demo','erp_grad_pr6_o2c_verify','erp_grad_pr6_integrated_demo','erp_grad_pr6_integrated_verify') AS allowed \gset
\if :allowed
SELECT pg_advisory_xact_lock(hashtextextended('demo-o2c-finance:'||:'token'::uuid::text,0)) AS locked \gset
SELECT jsonb_build_array(:'action',:'line'::int,:'invoice'::int,:'warehouse'::int,:'amount'::numeric) AS signature \gset
SELECT EXISTS(SELECT FROM demo_o2c.finance_requests WHERE token=:'token'::uuid) AS seen \gset
\if :seen
SELECT CASE WHEN payload=:'signature'::jsonb THEN outcome||'{"replayed":true}'::jsonb
            ELSE '{"result":"token_conflict"}'::jsonb END
FROM demo_o2c.finance_requests WHERE token=:'token'::uuid;
\else
-- All three operations use order, order-line and (when needed) invoice lock order.
SELECT q.order_id, q.item_id, q.invoiceable, q.returnable, q.unit_price, q.tax_rate,
       q.is_valid, q.allows_fractions
FROM (
 SELECT l.order_id, l.item_id, l.shipped_quantity-l.invoiced_quantity AS invoiceable,
        l.shipped_quantity-l.returned_quantity AS returnable, l.unit_price, l.tax_rate,
        so.status='CONFIRMED' AND so.ordered_on<=CURRENT_DATE AND i.is_active AND NOT i.is_serialized AS is_valid,
        u.allows_fractions
 FROM demo_o2c.orders d JOIN sales.sales_order so USING(order_id)
 JOIN sales.sales_order_line l USING(order_id) JOIN core.item i USING(item_id)
 JOIN core.unit_of_measure u USING(unit_code)
 WHERE l.order_line_id=:'line'::int
 FOR UPDATE OF so,l
) q
UNION ALL
SELECT NULL,NULL,NULL,NULL,NULL,NULL,false,false
WHERE NOT EXISTS(SELECT FROM demo_o2c.orders d JOIN sales.sales_order_line l USING(order_id)
                 WHERE l.order_line_id=:'line'::int)
\gset
SELECT coalesce(max(e.employee_id),0) AS actor
FROM core.employee e JOIN hr.employment h USING(employee_id)
WHERE e.employee_no='E-0004' AND e.is_active AND h.status='ACTIVE'
  AND h.hired_on<=CURRENT_DATE AND (h.left_on IS NULL OR h.left_on>=CURRENT_DATE)
\gset
SELECT :'is_valid'::boolean AND :'actor'::int>0 AS eligible,
       :'action'='invoice' AS invoice_action, :'action' IN ('payment','refund') AS payment_action,
       :'action'='return' AS return_action
\gset
\if :eligible
\if :invoice_action
SELECT :'amount'::numeric > 0 AND :'amount'::numeric <= :'invoiceable'::numeric
       AND (:'allows_fractions'::boolean OR trunc(:'amount'::numeric)=:'amount'::numeric) AS qty_ok
\gset
\if :qty_ok
WITH amounts AS (
 SELECT round(:'unit_price'::numeric * :'amount'::numeric,2) AS net
), invoice AS (
 INSERT INTO sales.customer_invoice(invoice_no,order_id,issued_on,due_on,subtotal_amount,tax_amount,issued_by)
 SELECT 'DINV-'||nextval('demo_o2c.finance_reference'),:'order_id'::int,CURRENT_DATE,CURRENT_DATE+30,
        net,round(net*:'tax_rate'::numeric/100,2),:'actor'::int FROM amounts
 RETURNING invoice_id,invoice_no,order_id
), line AS (
 INSERT INTO sales.customer_invoice_line(invoice_id,line_no,order_id,order_line_id,item_id,quantity,unit_price,tax_rate)
 SELECT invoice_id,1,order_id,:'line'::int,:'item_id'::int,:'amount'::numeric,:'unit_price'::numeric,:'tax_rate'::numeric
 FROM invoice RETURNING invoice_id,order_line_id
), marker AS (
 INSERT INTO demo_o2c.finance_invoices SELECT invoice_id,order_line_id FROM line RETURNING invoice_id
)
SELECT jsonb_build_object('result','invoiced','reference',i.invoice_no,'invoice_id',i.invoice_id) AS outcome
FROM invoice i JOIN marker m USING(invoice_id)
\gset
UPDATE sales.sales_order_line SET invoiced_quantity=invoiced_quantity+:'amount'::numeric WHERE order_line_id=:'line'::int;
\else
SELECT jsonb_build_object('result','not_invoiceable') AS outcome \gset
\endif
\else
SELECT bool_or(q.invoice_ok) AS invoice_ok, max(q.due) AS due, max(q.billed) AS billed,
       max(q.billed_price) AS billed_price, max(q.billed_tax) AS billed_tax FROM (
 SELECT i.status='ISSUED' AND i.issued_on<=CURRENT_DATE AS invoice_ok,
        i.total_amount-i.credited_amount-i.paid_amount+i.refunded_amount AS due,
        li.quantity AS billed, li.unit_price AS billed_price, li.tax_rate AS billed_tax
FROM sales.customer_invoice i JOIN demo_o2c.finance_invoices f USING(invoice_id)
JOIN sales.customer_invoice_line li USING(invoice_id)
WHERE i.invoice_id=:'invoice'::int AND f.order_line_id=:'line'::int AND i.order_id=:'order_id'::int
FOR UPDATE OF i) q
\gset
\if :{?invoice_ok}
\if :invoice_ok
\if :payment_action
SELECT :'amount'::numeric>0 AND :'amount'::numeric<=
         CASE WHEN :'action'='refund' THEN -:'due'::numeric ELSE :'due'::numeric END AS payment_ok \gset
\if :payment_ok
INSERT INTO sales.customer_payment(payment_no,invoice_id,payment_type,paid_on,amount,recorded_by)
VALUES (CASE WHEN :'action'='refund' THEN 'DREF-' ELSE 'DPAY-' END||nextval('demo_o2c.finance_reference'),
        :'invoice'::int,CASE WHEN :'action'='refund' THEN 'REFUND' ELSE 'PAYMENT' END,CURRENT_DATE,:'amount'::numeric,:'actor'::int)
RETURNING jsonb_build_object('result',CASE WHEN payment_type='REFUND' THEN 'refunded' ELSE 'paid' END,
                             'reference',payment_no,'invoice_id',invoice_id) AS outcome
\gset
SELECT :'action'='refund' AS refund_action \gset
\if :refund_action
UPDATE sales.customer_invoice SET refunded_amount=refunded_amount+:'amount'::numeric WHERE invoice_id=:'invoice'::int;
\else
UPDATE sales.customer_invoice SET paid_amount=paid_amount+:'amount'::numeric WHERE invoice_id=:'invoice'::int;
\endif
\else
SELECT jsonb_build_object('result','outside_balance') AS outcome \gset
\endif
\elif :return_action
SELECT coalesce(sum(r.quantity),0) AS previous_return
FROM sales.sales_return r JOIN sales.credit_note c USING(credit_note_id)
WHERE c.invoice_id=:'invoice'::int AND r.order_line_id=:'line'::int
\gset
SELECT :'amount'::numeric>0 AND :'amount'::numeric<=:'returnable'::numeric
       AND :'previous_return'::numeric+:'amount'::numeric<=:'billed'::numeric
       AND (:'allows_fractions'::boolean OR trunc(:'amount'::numeric)=:'amount'::numeric)
       AND EXISTS(SELECT FROM demo_o2c.warehouses WHERE location_id=:'warehouse'::int) AS return_ok
\gset
\if :return_ok
-- Round cumulative values first so split returns cannot over-credit by a cent.
WITH cumulative AS (
 SELECT round((:'previous_return'::numeric+:'amount'::numeric)*:'billed_price'::numeric,2) AS new_net,
        round(:'previous_return'::numeric*:'billed_price'::numeric,2) AS old_net
), credit AS (
 INSERT INTO sales.credit_note(credit_note_no,invoice_id,order_id,issued_on,reason,subtotal_amount,tax_amount,issued_by)
 SELECT 'DCN-'||nextval('demo_o2c.finance_reference'),:'invoice'::int,:'order_id'::int,CURRENT_DATE,
        'Synthetic demo return',new_net-old_net,
        round(new_net*:'billed_tax'::numeric/100,2)-round(old_net*:'billed_tax'::numeric/100,2),:'actor'::int
 FROM cumulative RETURNING credit_note_id,credit_note_no,subtotal_amount+tax_amount AS credit_amount
), movement AS (
 INSERT INTO inventory.stock_movement(movement_type,location_id,item_id,quantity,moved_on,recorded_by)
 VALUES ('SALE_RETURN',:'warehouse'::int,:'item_id'::int,:'amount'::numeric,CURRENT_DATE,:'actor'::int)
 RETURNING movement_id
), returned AS (
 INSERT INTO sales.sales_return(credit_note_id,order_id,order_line_id,item_id,location_id,quantity,movement_id)
 SELECT credit_note_id,:'order_id'::int,:'line'::int,:'item_id'::int,:'warehouse'::int,:'amount'::numeric,movement_id
 FROM credit CROSS JOIN movement
 RETURNING credit_note_id
)
SELECT jsonb_build_object('result','returned','reference',c.credit_note_no,'invoice_id',:'invoice'::int) AS outcome,
       c.credit_amount AS posted_credit
FROM returned r JOIN credit c USING(credit_note_id)
\gset
UPDATE sales.customer_invoice SET credited_amount=credited_amount+:'posted_credit'::numeric WHERE invoice_id=:'invoice'::int;
UPDATE sales.sales_order_line SET returned_quantity=returned_quantity+:'amount'::numeric WHERE order_line_id=:'line'::int;
\else
SELECT jsonb_build_object('result','not_returnable') AS outcome \gset
\endif
\else
SELECT jsonb_build_object('result','invalid_selection') AS outcome \gset
\endif
\else
SELECT jsonb_build_object('result','invoice_not_available') AS outcome \gset
\endif
\else
SELECT jsonb_build_object('result','invoice_not_available') AS outcome \gset
\endif
\endif
\else
SELECT jsonb_build_object('result','invalid_selection') AS outcome \gset
\endif
SELECT (:'outcome'::jsonb->>'result') IN ('invoiced','paid','returned','refunded') AS successful \gset
\if :successful
INSERT INTO demo_o2c.finance_requests(token,payload,outcome) VALUES (:'token'::uuid,:'signature'::jsonb,:'outcome'::jsonb);
\endif
SELECT :'outcome'::jsonb;
\endif
COMMIT;
\else
ROLLBACK;
SELECT '{"result":"forbidden"}'::jsonb;
\endif
