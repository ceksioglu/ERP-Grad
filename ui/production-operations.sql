\set ON_ERROR_STOP on
SELECT current_database() IN ('erp_grad_pr6_integrated_demo','erp_grad_pr6_integrated_verify','erp_grad_pr6_manufacturing_demo','erp_grad_pr6_manufacturing_verify') AS permitted \gset
\if :permitted
\else
    \warn Production operations must use an isolated demo database.
    SELECT 1 / 0;
\endif
BEGIN ISOLATION LEVEL READ COMMITTED;
-- The request is for the fixed demo order. Lock it before taking the snapshot
-- used for replay checks and inventory writes.
SELECT po.production_order_id AS work_order_id, d.location_id AS location_id, d.actor_id AS actor_id
FROM demo_production.scenario d JOIN production.production_order po USING(production_order_id)
FOR UPDATE OF po
\gset

SELECT po.status='RELEASED' AS released, po.status='IN_PROGRESS' AS started, po.status='COMPLETED' AS completed,
       pp.status='APPROVED' AS approved_plan,
       po.actual_start_date IS NOT NULL AND po.actual_start_date<=CURRENT_DATE AS started_valid,
       e.is_active AND EXISTS (
             SELECT FROM hr.employment h WHERE h.employee_id=e.employee_id AND h.status='ACTIVE'
             AND CURRENT_DATE BETWEEN h.hired_on AND coalesce(h.left_on,'infinity'::date)
       ) AS active_actor,
       i.is_active AND i.is_manufacturable AND b.status='APPROVED' AND r.status='APPROVED'
       AND po.planned_start_date BETWEEN b.effective_from AND coalesce(b.effective_to,'infinity'::date) AS valid_recipe,
       po.item_id AS item_id, po.planned_quantity AS planned, po.received_quantity=0 AS no_previous_output,
       i.is_serialized AS serialized, po.planned_quantity=trunc(po.planned_quantity) AND po.planned_quantity<=20 AS serial_qty_ok
FROM production.production_order po JOIN planning.production_plan_line pl USING(production_plan_line_id)
JOIN planning.production_plan pp USING(production_plan_id)
JOIN engineering.bom b ON b.bom_id=po.bom_id JOIN engineering.routing r ON r.routing_id=po.routing_id
JOIN core.item i ON i.item_id=po.item_id JOIN core.employee e ON e.employee_id=:'actor_id'::int
WHERE po.production_order_id=:'work_order_id'::int
FOR SHARE OF pp,b,r,e
\gset

SELECT :'action'='start' AS request_start, :'action'='complete' AS request_complete \gset
\if :request_start
    \if :completed
        SELECT json_build_object('result','already_completed','order_status','COMPLETED') AS result \gset
    \elif :started
        SELECT json_build_object('result','already_started','order_status','IN_PROGRESS') AS result \gset
    \elif :released
        SELECT EXISTS (
          SELECT FROM production.production_order_component c WHERE c.production_order_id=:'work_order_id'::int
        ) AND NOT EXISTS (
          SELECT FROM production.production_order po JOIN engineering.bom b USING (bom_id)
          JOIN engineering.bom_line bl USING (bom_id)
          LEFT JOIN production.production_order_component c
            ON c.production_order_id=po.production_order_id AND c.component_item_id=bl.component_item_id
          JOIN core.item i ON i.item_id=bl.component_item_id
          JOIN core.unit_of_measure u ON u.unit_code=i.unit_code
          WHERE po.production_order_id=:'work_order_id'::int
          AND (c.required_quantity IS DISTINCT FROM round(po.planned_quantity / b.base_quantity * bl.quantity_per *
                       (1 + bl.scrap_percent / 100),3)
               OR c.issued_quantity<>0 OR NOT (i.is_active AND i.is_consumable)
               OR (NOT u.allows_fractions AND c.required_quantity<>trunc(c.required_quantity)))
        ) AS valid_materials, NOT EXISTS (
          SELECT FROM production.production_order_component c
          LEFT JOIN inventory.stock_balance b ON b.item_id=c.component_item_id AND b.location_id=:'location_id'::int
          WHERE c.production_order_id=:'work_order_id'::int AND coalesce(b.quantity_on_hand,0)<c.required_quantity
        ) AS enough_stock \gset
        \if :approved_plan
            \if :active_actor
                \if :valid_recipe
                    \if :valid_materials
                        \if :enough_stock
                            WITH moved AS (
                                INSERT INTO inventory.stock_movement(movement_type,location_id,item_id,quantity,moved_on,recorded_by)
                                SELECT 'PROD_ISSUE',:'location_id'::int,c.component_item_id,c.required_quantity,CURRENT_DATE,:'actor_id'::int
                                FROM production.production_order_component c WHERE c.production_order_id=:'work_order_id'::int
                                ORDER BY c.component_item_id RETURNING movement_id,location_id,item_id,quantity
                            ), posted AS (
                                INSERT INTO production.material_movement(production_order_id,component_item_id,location_id,quantity,movement_id)
                                SELECT :'work_order_id'::int,item_id,location_id,quantity,movement_id FROM moved
                                RETURNING component_item_id,quantity
                            )
                            UPDATE production.production_order_component c SET issued_quantity=c.issued_quantity+p.quantity
                            FROM posted p WHERE c.production_order_id=:'work_order_id'::int AND c.component_item_id=p.component_item_id;
                            UPDATE production.production_order SET status='IN_PROGRESS',actual_start_date=CURRENT_DATE
                            WHERE production_order_id=:'work_order_id'::int;
                            UPDATE production.production_order_operation SET status='IN_PROGRESS'
                            WHERE production_order_id=:'work_order_id'::int AND status='WAITING';
                            SELECT json_build_object('result','started','order_status','IN_PROGRESS') AS result \gset
                        \else
                            SELECT json_build_object('result','low_stock') AS result \gset
                        \endif
                    \else
                        SELECT json_build_object('result','invalid_materials') AS result \gset
                    \endif
                \else
                    SELECT json_build_object('result','invalid_recipe') AS result \gset
                \endif
            \else
                SELECT json_build_object('result','inactive_actor') AS result \gset
            \endif
        \else
            SELECT json_build_object('result','plan_not_approved') AS result \gset
        \endif
    \else
        SELECT json_build_object('result','order_not_released') AS result \gset
    \endif
\elif :request_complete
    \if :completed
        SELECT json_build_object('result','already_completed','order_status','COMPLETED') AS result \gset
    \elif :started_valid
        \if :started
            SELECT EXISTS (
              SELECT FROM production.production_order_component WHERE production_order_id=:'work_order_id'::int
            ) AND NOT EXISTS (
              SELECT FROM production.production_order_component c WHERE c.production_order_id=:'work_order_id'::int
              AND (c.issued_quantity<>c.required_quantity OR c.issued_quantity<>coalesce((
                  SELECT sum(CASE m.movement_type WHEN 'PROD_ISSUE' THEN m.quantity WHEN 'PROD_RETURN' THEN -m.quantity END)
                  FROM production.material_movement mm JOIN inventory.stock_movement m USING(movement_id)
                  WHERE mm.production_order_id=c.production_order_id AND mm.component_item_id=c.component_item_id
              ),0))
            ) AS materials_ready,
            NOT EXISTS (SELECT FROM production.item_unit WHERE production_order_id=:'work_order_id'::int)
            AND NOT EXISTS (SELECT FROM production.production_receipt WHERE production_order_id=:'work_order_id'::int)
            AS new_receipt \gset
            \if :materials_ready
                \if :active_actor
                    \if :new_receipt
                        \if :no_previous_output
                            SELECT NOT :'serialized'::boolean OR :'serial_qty_ok'::boolean AS valid_output \gset
                            \if :valid_output
                                WITH moved AS (
                                    INSERT INTO inventory.stock_movement(movement_type,location_id,item_id,quantity,moved_on,recorded_by)
                                    VALUES ('PROD_RECEIPT',:'location_id'::int,:'item_id'::int,:'planned'::numeric,CURRENT_DATE,:'actor_id'::int)
                                    RETURNING movement_id,location_id,item_id,quantity
                                )
                                INSERT INTO production.production_receipt(production_order_id,item_id,location_id,quantity,movement_id,inspected_by)
                                SELECT :'work_order_id'::int,item_id,location_id,quantity,movement_id,:'actor_id'::int FROM moved;
                                \if :serialized
                                    INSERT INTO production.item_unit(item_id,production_order_id,serial_number)
                                    SELECT :'item_id'::int,:'work_order_id'::int,'P2M-DEMO-'||:'work_order_id'||'-'||n
                                    FROM generate_series(1,:'planned'::numeric::int) AS n;
                                \endif
                                UPDATE production.production_order
                                SET status='COMPLETED',received_quantity=planned_quantity,actual_finish_date=CURRENT_DATE
                                WHERE production_order_id=:'work_order_id'::int;
                                UPDATE production.production_order_operation SET status='COMPLETED'
                                WHERE production_order_id=:'work_order_id'::int;
                                SELECT json_build_object('result','completed','order_status','COMPLETED') AS result \gset
                            \else
                                SELECT json_build_object('result','invalid_output') AS result \gset
                            \endif
                        \else
                            SELECT json_build_object('result','unsupported_partial_output') AS result \gset
                        \endif
                    \else
                        SELECT json_build_object('result','unsupported_partial_output') AS result \gset
                    \endif
                \else
                    SELECT json_build_object('result','inactive_actor') AS result \gset
                \endif
            \else
                SELECT json_build_object('result','materials_not_issued') AS result \gset
            \endif
        \else
            SELECT json_build_object('result','order_not_started') AS result \gset
        \endif
    \else
        SELECT json_build_object('result','order_not_started') AS result \gset
    \endif
\else
    SELECT json_build_object('result','invalid_action') AS result \gset
\endif
COMMIT;
\echo :result
