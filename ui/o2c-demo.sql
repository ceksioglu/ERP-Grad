BEGIN;
DO $$ BEGIN
 IF current_database() NOT IN ('erp_grad_pr6_o2c_demo','erp_grad_pr6_o2c_verify', 'erp_grad_pr6_integrated_demo', 'erp_grad_pr6_integrated_verify') THEN
    RAISE EXCEPTION 'Use a separate O2C demo database only';
 END IF;
END $$;
CREATE SCHEMA demo_o2c;
CREATE TABLE demo_o2c.orders(order_id integer PRIMARY KEY REFERENCES sales.sales_order);
CREATE TABLE demo_o2c.warehouses(location_id integer PRIMARY KEY REFERENCES inventory.stock_location);
CREATE TABLE demo_o2c.requests(
 token uuid PRIMARY KEY, line_id integer NOT NULL REFERENCES sales.sales_order_line,
 location_id integer NOT NULL REFERENCES inventory.stock_location, qty numeric(12,3) NOT NULL,
 movement_id integer NOT NULL UNIQUE REFERENCES inventory.stock_movement
);
DO $$
DECLARE actor integer; customer integer; item_key integer;
         warehouse integer; empty_warehouse integer; ord integer; ord_b integer; ord_draft integer;
BEGIN
 SELECT employee_id INTO STRICT actor FROM core.employee WHERE employee_no='E-0004';
 SELECT customer_id INTO STRICT customer FROM core.customer WHERE customer_code='M-0001';
 SELECT item_id INTO STRICT item_key FROM core.item WHERE item_code='MM-0001';
 INSERT INTO inventory.stock_location(location_code,location_name,location_type)
 VALUES ('O2C-UI-A','Demo Merkez Depo','WAREHOUSE') RETURNING location_id INTO warehouse;
 INSERT INTO inventory.stock_location(location_code,location_name,location_type)
 VALUES ('O2C-UI-B','Demo Yedek Depo','WAREHOUSE') RETURNING location_id INTO empty_warehouse;
 INSERT INTO demo_o2c.warehouses VALUES (warehouse),(empty_warehouse);
 INSERT INTO inventory.stock_movement(movement_type,location_id,item_id,quantity,moved_on,recorded_by,reason)
 VALUES ('ADJUSTMENT_IN',warehouse,item_key,5,CURRENT_DATE,actor,'O2C demo opening balance');
 INSERT INTO sales.sales_order(order_no,customer_id,ordered_on,currency_code,created_by)
 VALUES ('O2C-UI-101',customer,CURRENT_DATE,'TRY',actor) RETURNING order_id INTO ord;
 INSERT INTO sales.sales_order_line(order_id,line_no,item_id,quantity,unit_price,tax_rate) VALUES (ord,1,item_key,4,100,0),(ord,2,item_key,3,100,0);
 UPDATE sales.sales_order SET status='CONFIRMED' WHERE order_id=ord;
 INSERT INTO sales.sales_order(order_no,customer_id,ordered_on,currency_code,created_by)
 VALUES ('O2C-UI-102',customer,CURRENT_DATE,'TRY',actor) RETURNING order_id INTO ord_b;
 INSERT INTO sales.sales_order_line(order_id,line_no,item_id,quantity,unit_price,tax_rate) VALUES (ord_b,1,item_key,6,100,0);
 UPDATE sales.sales_order SET status='CONFIRMED' WHERE order_id=ord_b;
 INSERT INTO sales.sales_order(order_no,customer_id,ordered_on,currency_code,created_by)
 VALUES ('O2C-UI-103',customer,CURRENT_DATE,'TRY',actor) RETURNING order_id INTO ord_draft;
 INSERT INTO sales.sales_order_line(order_id,line_no,item_id,quantity,unit_price,tax_rate)
 VALUES (ord_draft,1,item_key,1,100,0);
 INSERT INTO demo_o2c.orders VALUES (ord),(ord_b),(ord_draft);
END $$;
CREATE VIEW demo_o2c.order_lines AS
 SELECT so.order_id,so.order_no,l.order_line_id,l.line_no,i.item_id,i.item_code,i.item_name,i.unit_code AS unit_of_measure,
    l.quantity AS ordered,l.quantity-l.shipped_quantity AS remaining
 FROM demo_o2c.orders q JOIN sales.sales_order so USING(order_id)
 JOIN sales.sales_order_line l USING(order_id) JOIN core.item i USING(item_id)
 WHERE so.status='CONFIRMED';
CREATE VIEW demo_o2c.stock AS
 SELECT w.location_id,w.location_name,i.item_id,coalesce(b.quantity_on_hand,0) AS balance
 FROM demo_o2c.warehouses d JOIN inventory.stock_location w USING(location_id)
 CROSS JOIN (SELECT DISTINCT item_id FROM demo_o2c.order_lines) i
 LEFT JOIN inventory.stock_balance b ON (b.location_id,b.item_id)=(w.location_id,i.item_id);
COMMIT;
