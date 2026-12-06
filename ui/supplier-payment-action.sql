\set ON_ERROR_STOP on
SELECT current_database() IN ('erp_grad_pr6_integrated_demo','erp_grad_pr6_integrated_verify') AS permitted \gset
\if :permitted
\else
 SELECT 1 / 0;
\endif
\if :approve
 SELECT json_build_object('result',purchasing.approve_supplier_invoice(
     :'invoice_id'::integer,e.employee_id,:'acknowledge'::boolean))
 FROM core.employee e WHERE e.employee_no='E-0001';
\else
 SELECT row_to_json(p) FROM purchasing.record_supplier_payment(
    :'invoice_id'::integer,:'request_id'::uuid,:'amount'::numeric,:'paid_on'::date,
    (SELECT e.employee_id FROM core.employee e WHERE e.employee_no='E-0006')) p;
\endif
