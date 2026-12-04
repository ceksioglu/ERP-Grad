\set ON_ERROR_STOP on
SELECT current_database() IN ('erp_grad_pr6_integrated_demo','erp_grad_pr6_integrated_verify','erp_grad_pr6_manufacturing_demo','erp_grad_pr6_manufacturing_verify') AS permitted \gset
\if :permitted
\else
    \warn Production operations fixture is for isolated demo databases only.
    SELECT 1 / 0;
\endif

BEGIN;
CREATE SCHEMA demo_production;
CREATE TABLE demo_production.scenario (
    sole_row boolean PRIMARY KEY DEFAULT true CHECK (sole_row),
    production_order_id integer NOT NULL REFERENCES production.production_order,
    location_id integer NOT NULL REFERENCES inventory.stock_location,
    actor_id integer NOT NULL REFERENCES core.employee
);

DO $$
DECLARE
    actor integer; location integer; frame integer; fittings integer; product integer;
    approved_bom integer; approved_routing integer; route_step integer;
    plan integer; plan_line integer; work_order integer;
BEGIN
    SELECT employee_id INTO STRICT actor FROM core.employee WHERE employee_no='E-0005';
    INSERT INTO inventory.stock_location(location_code,location_name,location_type)
    VALUES ('PR6-MFG-DEMO','Production demo warehouse','WAREHOUSE') RETURNING location_id INTO location;
    INSERT INTO core.item(item_code,item_name,category_code,unit_code,is_consumable)
    VALUES ('DEMO-FRAME','Unassembled furniture frame','RAW_MATERIAL','PIECE',true) RETURNING item_id INTO frame;
    INSERT INTO core.item(item_code,item_name,category_code,unit_code,is_consumable)
    VALUES ('DEMO-FITTING','Fitting pack','COMPONENT','PACK',true) RETURNING item_id INTO fittings;
    INSERT INTO core.item(item_code,item_name,category_code,unit_code,is_manufacturable,is_sellable,is_serialized,list_price)
    VALUES ('DEMO-KIT','Assembled furniture kit','FINISHED_GOOD','PIECE',true,true,true,1500) RETURNING item_id INTO product;
    INSERT INTO engineering.bom(item_id,revision,status,base_quantity,effective_from,approved_by)
    VALUES (product,'A','APPROVED',1,CURRENT_DATE,actor) RETURNING bom_id INTO approved_bom;
    INSERT INTO engineering.bom_line(bom_id,line_no,component_item_id,quantity_per)
    VALUES (approved_bom,1,frame,2),(approved_bom,2,fittings,3);
    INSERT INTO engineering.routing(item_id,revision,status)
    VALUES (product,'A','APPROVED') RETURNING routing_id INTO approved_routing;
    INSERT INTO engineering.routing_operation(routing_id,operation_no,operation_name,work_center_id,setup_minutes,run_minutes_per_unit)
    SELECT approved_routing,10,'Assemble and inspect kit',work_center_id,5,10
    FROM engineering.work_center WHERE work_center_code='WC-MONTAJ' RETURNING routing_operation_id INTO route_step;
    INSERT INTO planning.production_plan(plan_no,plan_name,period_start,period_end,status,created_by,approved_by)
    VALUES ('PR6-MFG-PLAN','Production operations demo',CURRENT_DATE,CURRENT_DATE+7,'APPROVED',actor,actor)
    RETURNING production_plan_id INTO plan;
    INSERT INTO planning.production_plan_line(production_plan_id,line_no,item_id,planned_quantity,assigned_quantity,planned_start_date,planned_finish_date)
    VALUES (plan,1,product,1,1,CURRENT_DATE,CURRENT_DATE+7) RETURNING production_plan_line_id INTO plan_line;
    INSERT INTO production.production_order(order_no,production_plan_line_id,item_id,bom_id,routing_id,planned_quantity,status,planned_start_date,planned_finish_date,responsible_employee_id)
    VALUES ('PR6-MFG-ORDER',plan_line,product,approved_bom,approved_routing,1,'RELEASED',CURRENT_DATE,CURRENT_DATE+7,actor)
    RETURNING production_order_id INTO work_order;
    INSERT INTO production.production_order_component(production_order_id,bom_id,component_item_id,required_quantity)
    SELECT work_order,bl.bom_id,bl.component_item_id,bl.quantity_per FROM engineering.bom_line bl WHERE bl.bom_id=approved_bom;
    INSERT INTO production.production_order_operation(production_order_id,routing_id,routing_operation_id,planned_setup_minutes,planned_run_minutes)
    VALUES (work_order,approved_routing,route_step,5,10);
    INSERT INTO inventory.stock_movement(movement_type,location_id,item_id,quantity,moved_on,recorded_by,reason)
    VALUES ('ADJUSTMENT_IN',location,frame,6,CURRENT_DATE,actor,'Synthetic demo opening stock'),
           ('ADJUSTMENT_IN',location,fittings,8,CURRENT_DATE,actor,'Synthetic demo opening stock');
    INSERT INTO demo_production.scenario(production_order_id,location_id,actor_id) VALUES (work_order,location,actor);
END $$;

CREATE VIEW demo_production.status AS
SELECT po.order_no, po.status, pp.status AS plan_status, item.item_code, item.item_name, item.unit_code,
       po.planned_quantity, po.received_quantity, coalesce(b.quantity_on_hand,0) AS finished_stock, po.actual_start_date,po.actual_finish_date,
       w.location_name, w.location_code,
       coalesce((SELECT jsonb_agg(jsonb_build_object(
                   'item_code', ci.item_code, 'item_name', ci.item_name, 'unit_code', ci.unit_code,
                   'required', c.required_quantity, 'issued', c.issued_quantity, 'stock', coalesce(cb.quantity_on_hand,0)
               ) ORDER BY ci.item_code)
                 FROM production.production_order_component c
                 JOIN core.item ci ON ci.item_id=c.component_item_id
                 LEFT JOIN inventory.stock_balance cb ON cb.item_id=ci.item_id AND cb.location_id=d.location_id
                 WHERE c.production_order_id=po.production_order_id),'[]'::jsonb) AS materials,
       coalesce((SELECT jsonb_agg(jsonb_build_object('operation',ro.operation_name,'status',op.status) ORDER BY ro.operation_no)
                 FROM production.production_order_operation op JOIN engineering.routing_operation ro USING(routing_operation_id)
                 WHERE op.production_order_id=po.production_order_id),'[]'::jsonb) AS operations,
       coalesce((SELECT jsonb_agg(serial_number ORDER BY serial_number)
                 FROM production.item_unit WHERE production_order_id=po.production_order_id),'[]'::jsonb) AS serials,
       coalesce((SELECT jsonb_agg(jsonb_build_object('reference','MOV-'||m.movement_id,'kind',m.movement_type,
                            'item_code',i.item_code,'unit_code',i.unit_code,'quantity',m.quantity,'date',m.moved_on)
                            ORDER BY m.movement_id)
                 FROM inventory.stock_movement m JOIN core.item i USING(item_id)
                 WHERE m.movement_id IN (
                     SELECT movement_id FROM production.material_movement WHERE production_order_id=po.production_order_id
                     UNION ALL
                     SELECT movement_id FROM production.production_receipt WHERE production_order_id=po.production_order_id
                 )),'[]'::jsonb) AS movements
FROM demo_production.scenario d
JOIN production.production_order po USING(production_order_id)
JOIN planning.production_plan_line pl USING(production_plan_line_id)
JOIN planning.production_plan pp USING(production_plan_id)
JOIN core.item item ON item.item_id=po.item_id
JOIN inventory.stock_location w USING(location_id)
LEFT JOIN inventory.stock_balance b ON b.location_id=d.location_id AND b.item_id=po.item_id;
COMMIT;
