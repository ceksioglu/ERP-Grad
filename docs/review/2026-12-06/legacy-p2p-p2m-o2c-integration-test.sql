
-- Isolated integration regression: approved P2P receipt → finished manufacture → O2C shipment.
-- Run from the repository root against a NEW erp_grad_o2c_verify database only:
-- psql -X -v ON_ERROR_STOP=1 -d erp_grad_o2c_verify -f database/sql/db_init.sql -f database/sql/o2c-database.sql -f database/sql/p2m-database.sql -f database/sql/p2p_schema.sql -f database/sql/p2p-inventory-bridge.sql -f ui/o2c-demo.sql -f database/sql/p2p-p2m-o2c-integration-test.sql
-- This file rolls back its fixtures. The prerequisites install schema and sample data.
BEGIN;
DO $$ BEGIN
 IF current_database() <> 'erp_grad_o2c_verify' THEN
   RAISE EXCEPTION 'This test requires an isolated erp_grad_o2c_verify database';
 END IF;
END $$;
DO $$
DECLARE actor int; vendor int; customer int; item int; warehouse int; so int; sol int; plan int; pl int; prod int;
 leg int; leg_b int; leg_r int; leg_pl int; leg_prod int; b int; r int; po int; gr int; rec int; entry record; stock numeric; total int; issued int; reply text; token uuid := '00000000-0000-4000-8000-000000000001';
BEGIN
 SELECT employee_id INTO STRICT actor FROM public.employee WHERE employee_no='E-0004';
 SELECT supplier_id INTO STRICT vendor FROM public.supplier WHERE supplier_code='T-0001';
 SELECT customer_id INTO STRICT customer FROM public.customer WHERE customer_code='M-0001';
 SELECT item_id INTO STRICT item FROM public.item WHERE item_code='MM-0001';
 SELECT bom_id,routing_id INTO STRICT b,r FROM production.production_order WHERE order_no='UE-2026-0002';
 INSERT INTO inventory.stock_location(location_code,location_name,location_type) VALUES ('E2E-WH','Empty E2E Warehouse','WAREHOUSE') RETURNING location_id INTO warehouse;
 INSERT INTO demo_o2c.warehouses VALUES (warehouse);
 INSERT INTO sales.sales_order(order_no,customer_id,ordered_on,currency_code,created_by) VALUES ('E2E-SO',customer,current_date,'TRY',actor) RETURNING order_id INTO so;
 INSERT INTO sales.sales_order_line(order_id,line_no,item_id,quantity,unit_price) VALUES (so,1,item,1,9800) RETURNING order_line_id INTO sol;
 UPDATE sales.sales_order SET status='CONFIRMED' WHERE order_id=so;
 INSERT INTO demo_o2c.orders VALUES (so);
 IF demo_o2c.ship(token,sol,warehouse,1)->>'result' <> 'low_stock' THEN RAISE EXCEPTION 'Shipment worked without finished stock'; END IF;
 INSERT INTO planning.production_plan(plan_no,plan_name,period_start,period_end,status,created_by,approved_by) VALUES ('E2E-PLAN','E2E plan',current_date,current_date,'ONAYLANDI',actor,actor) RETURNING production_plan_id INTO plan;
 INSERT INTO planning.production_plan_line(production_plan_id,line_no,item_id,sales_order_line_id,planned_quantity,planned_start_date,planned_finish_date) VALUES (plan,1,item,sol,1,current_date,current_date) RETURNING production_plan_line_id INTO pl;
 INSERT INTO production.production_order(order_no,production_plan_line_id,item_id,bom_id,routing_id,planned_quantity,status,planned_start_date,planned_finish_date,actual_start_date,responsible_employee_id)
 VALUES ('E2E-PROD',pl,item,b,r,1,'DEVAM_EDIYOR',current_date,current_date,current_date,actor) RETURNING production_order_id INTO prod;
 INSERT INTO production.production_order_component(production_order_id,bom_id,component_item_id,required_quantity)
 SELECT prod,b,bl.component_item_id,round(bl.quantity_per / bom.base_quantity * (1+bl.scrap_percent/100),3)
 FROM engineering.bom_line bl JOIN engineering.bom bom USING(bom_id) WHERE bl.bom_id=b;
 SELECT item_id INTO STRICT leg FROM public.item WHERE item_code='YM-0001';
 SELECT bom_id INTO STRICT leg_b FROM engineering.bom WHERE item_id=leg AND revision='A';
 SELECT routing_id INTO STRICT leg_r FROM engineering.routing WHERE item_id=leg AND revision='A';
 INSERT INTO planning.production_plan_line(production_plan_id,line_no,item_id,planned_quantity,planned_start_date,planned_finish_date) VALUES (plan,2,leg,4,current_date,current_date) RETURNING production_plan_line_id INTO leg_pl;
 INSERT INTO production.production_order(order_no,production_plan_line_id,item_id,bom_id,routing_id,planned_quantity,status,planned_start_date,planned_finish_date,actual_start_date,responsible_employee_id)
 VALUES ('E2E-LEGS',leg_pl,leg,leg_b,leg_r,4,'DEVAM_EDIYOR',current_date,current_date,current_date,actor) RETURNING production_order_id INTO leg_prod;
 INSERT INTO production.production_order_component(production_order_id,bom_id,component_item_id,required_quantity)
 SELECT leg_prod,leg_b,bl.component_item_id,round(4 * bl.quantity_per / bom.base_quantity * (1+bl.scrap_percent/100),3)
 FROM engineering.bom_line bl JOIN engineering.bom bom USING(bom_id) WHERE bl.bom_id=leg_b;
 SELECT component_item_id,required_quantity INTO STRICT entry FROM production.production_order_component WHERE production_order_id=prod AND component_item_id=(SELECT item_id FROM public.item WHERE item_code='YM-0001');
 BEGIN
  INSERT INTO production.material_issue(production_order_id,component_item_id,location_id,quantity,issued_by,issued_at)
  VALUES (prod,entry.component_item_id,warehouse,entry.required_quantity,actor,now());
  RAISE EXCEPTION 'Issue worked without raw stock';
 EXCEPTION WHEN check_violation THEN IF SQLERRM NOT LIKE 'Insufficient stock%' THEN RAISE; END IF; END;
 INSERT INTO purchasing.purchase_order(po_no,supplier_id,order_date,expected_delivery_date,created_by,status)
 VALUES ('E2E-PO',vendor,current_date,current_date,actor,'APPROVED') RETURNING order_id INTO po;
 INSERT INTO purchasing.purchase_order_line(order_id,line_no,item_id,ordered_quantity,unit_price)
 SELECT po,row_number() over(order by component_item_id),component_item_id,sum(required_quantity),1
 FROM production.production_order_component WHERE production_order_id IN (prod,leg_prod) AND component_item_id<>leg GROUP BY component_item_id;
 INSERT INTO purchasing.goods_receipt(receipt_no,order_id,supplier_id,location_id,delivery_note_no,received_by,status)
 VALUES ('E2E-GR',po,vendor,warehouse,'E2E-DN',actor,'INSPECTED') RETURNING receipt_id INTO gr;
 INSERT INTO purchasing.goods_receipt_line(receipt_id,line_no,order_line_id,item_id,received_quantity,accepted_quantity)
 SELECT gr,line_no,order_line_id,item_id,ordered_quantity,ordered_quantity FROM purchasing.purchase_order_line WHERE order_id=po;
 total := purchasing.post_goods_receipt(gr);
 IF total <> 3 OR purchasing.post_goods_receipt(gr) <> 0 THEN RAISE EXCEPTION 'Unexpected count or duplicate posting'; END IF;
 FOR entry IN SELECT c.*,i.item_code FROM production.production_order_component c JOIN public.item i ON i.item_id=c.component_item_id WHERE production_order_id=leg_prod ORDER BY i.item_code LOOP
  INSERT INTO production.material_issue(production_order_id,component_item_id,location_id,quantity,issued_by,issued_at)
  VALUES (leg_prod,entry.component_item_id,warehouse,entry.required_quantity,actor,now());
  RAISE NOTICE 'Leg production consumed % x %',entry.required_quantity,entry.item_code;
 END LOOP;
 INSERT INTO production.production_receipt(production_order_id,location_id,quantity,received_by,received_at)
 VALUES (leg_prod,warehouse,4,actor,now()) RETURNING production_receipt_id INTO rec;
 IF NOT EXISTS (SELECT FROM inventory.inventory_movement WHERE production_receipt_id=rec AND movement_type='PROD_RECEIPT' AND quantity=4) THEN RAISE EXCEPTION 'Leg receipt lacks movement'; END IF;
 UPDATE production.production_order SET status='TAMAMLANDI',actual_finish_date=current_date WHERE production_order_id=leg_prod;
 FOR entry IN SELECT c.*,i.item_code FROM production.production_order_component c JOIN public.item i ON i.item_id=c.component_item_id WHERE production_order_id=prod ORDER BY i.item_code LOOP
  SELECT quantity_on_hand INTO STRICT stock FROM inventory.stock_balance WHERE location_id=warehouse AND item_id=entry.component_item_id;
  IF stock <> entry.required_quantity THEN RAISE EXCEPTION 'Receipt did not fill stock: %',entry.item_code; END IF;
  INSERT INTO production.material_issue(production_order_id,component_item_id,location_id,quantity,issued_by,issued_at)
  VALUES (prod,entry.component_item_id,warehouse,entry.required_quantity,actor,now()) RETURNING material_issue_id INTO issued;
  IF NOT EXISTS (SELECT FROM inventory.inventory_movement WHERE material_issue_id=issued AND movement_type='PROD_ISSUE' AND quantity=stock) THEN RAISE EXCEPTION 'Issue lacks ledger entry'; END IF;
  IF coalesce((SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id=warehouse AND item_id=entry.component_item_id),0) <> 0 THEN RAISE EXCEPTION 'Incorrect material balance'; END IF;
  RAISE NOTICE 'Table production consumed % x %; component balance now 0',stock,entry.item_code;
 END LOOP;
 INSERT INTO production.production_receipt(production_order_id,location_id,quantity,received_by,received_at)
 VALUES (prod,warehouse,1,actor,now()) RETURNING production_receipt_id INTO rec;
 IF NOT EXISTS (SELECT FROM inventory.inventory_movement WHERE production_receipt_id=rec AND movement_type='PROD_RECEIPT' AND quantity=1) THEN RAISE EXCEPTION 'Finished receipt lacks movement'; END IF;
 IF (SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id=warehouse AND item_id=item) IS DISTINCT FROM 1 THEN RAISE EXCEPTION 'Missing finished stock'; END IF;
 UPDATE production.production_order SET status='TAMAMLANDI',actual_finish_date=current_date WHERE production_order_id=prod;
 reply := demo_o2c.ship(token,sol,warehouse,1);
 IF reply::json->>'result' <> 'shipped' OR demo_o2c.ship(token,sol,warehouse,1)->>'result' <> 'already_shipped' THEN RAISE EXCEPTION 'Shipment/retry failed: %',reply; END IF;
 IF coalesce((SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id=warehouse AND item_id=item),0) <> 0 OR (SELECT remaining FROM demo_o2c.order_lines WHERE order_line_id=sol) IS DISTINCT FROM 0 THEN RAISE EXCEPTION 'Sale did not clear balances'; END IF;
 IF (SELECT count(*) FROM inventory.inventory_movement WHERE location_id=warehouse) <> 12 THEN RAISE EXCEPTION 'Unexpected movement count'; END IF;
 RAISE NOTICE 'PASS: E2E-GR → E2E-PROD → E2E-SO: MM-0001 +1, -1, 0 remaining, shipment %',reply;
END $$;
SET CONSTRAINTS ALL IMMEDIATE;
ROLLBACK;
