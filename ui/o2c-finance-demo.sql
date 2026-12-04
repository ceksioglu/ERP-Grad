-- Local demo ledger for O2C invoice, incoming payment and billed-goods return.
\set ON_ERROR_STOP on
BEGIN;
SELECT current_database() IN ('erp_grad_pr6_o2c_demo','erp_grad_pr6_o2c_verify','erp_grad_pr6_integrated_demo','erp_grad_pr6_integrated_verify') AS allowed \gset
\if :allowed
-- Use an un-serialized sellable item so no serial life-cycle is implied by this fixture.
DO $$
DECLARE actor int; customer int; item_key int; warehouse int; sale int;
BEGIN
 SELECT employee_id INTO STRICT actor FROM core.employee WHERE employee_no='E-0004';
 SELECT customer_id INTO STRICT customer FROM core.customer WHERE customer_code='M-0001';
 SELECT item_id INTO STRICT item_key FROM core.item WHERE item_code='MM-0002' AND is_sellable AND NOT is_serialized;
 SELECT location_id INTO STRICT warehouse FROM inventory.stock_location WHERE location_code='O2C-UI-A';
 INSERT INTO inventory.stock_movement(movement_type,location_id,item_id,quantity,moved_on,recorded_by,reason)
 VALUES ('ADJUSTMENT_IN',warehouse,item_key,5,CURRENT_DATE,actor,'O2C finance demo opening balance');
 INSERT INTO sales.sales_order(order_no,customer_id,ordered_on,currency_code,status,created_by)
 VALUES ('O2C-FIN-101',customer,CURRENT_DATE,'TRY','CONFIRMED',actor) RETURNING order_id INTO sale;
 INSERT INTO sales.sales_order_line(order_id,line_no,item_id,quantity,unit_price,tax_rate)
 VALUES(sale,1,item_key,4,100,20);
 INSERT INTO demo_o2c.orders VALUES(sale);
END $$;
CREATE SEQUENCE demo_o2c.finance_reference;
CREATE TABLE demo_o2c.finance_invoices (
    invoice_id integer PRIMARY KEY REFERENCES sales.customer_invoice,
    order_line_id integer NOT NULL REFERENCES sales.sales_order_line
);
CREATE TABLE demo_o2c.finance_requests (
    token uuid PRIMARY KEY,
    payload jsonb NOT NULL,
    outcome jsonb NOT NULL
);
COMMIT;
\else
ROLLBACK;
\endif
