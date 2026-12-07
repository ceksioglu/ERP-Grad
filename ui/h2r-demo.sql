BEGIN;
DO $$
BEGIN
 IF current_database() NOT IN ('erp_grad_pr6_h2r_demo','erp_grad_pr6_h2r_verify', 'erp_grad_pr6_integrated_demo', 'erp_grad_pr6_integrated_verify') THEN
   RAISE EXCEPTION 'Use an isolated PR6 H2R database only';
 END IF;
END $$;
CREATE SCHEMA demo_h2r;
CREATE TABLE demo_h2r.people(
 employee_id integer PRIMARY KEY REFERENCES core.employee,
 may_assign boolean NOT NULL
);
CREATE TABLE demo_h2r.positions(position_id integer PRIMARY KEY REFERENCES hr.position);
-- Capture only the department label for demo assignments created via this workflow.
CREATE TABLE demo_h2r.assignment_department_label(
 assignment_id integer PRIMARY KEY REFERENCES hr.assignment(assignment_id) ON DELETE CASCADE,
 department_name text NOT NULL
);
DO $$
DECLARE d integer; manager_position integer;
BEGIN
 SELECT department_id INTO STRICT d FROM core.department WHERE department_code='SAT';
 INSERT INTO hr.position(position_code,position_title)
 VALUES ('H2RUI-MANAGER','Örnek Birim Yöneticisi') RETURNING position_id INTO manager_position;
 WITH ins AS (
  INSERT INTO hr.position(position_code,position_title)
  VALUES ('H2RUI-ASSOC','Operasyon Uzmanı'),('H2RUI-COORD','Süreç Koordinatörü')
  RETURNING position_id
 ) INSERT INTO demo_h2r.positions SELECT position_id FROM ins;
 WITH ins AS (
  INSERT INTO core.employee(employee_no,first_name,last_name)
  VALUES ('H2RUI-01','Deniz','Örnek'),('H2RUI-02','Ekin','Örnek'),
         ('H2RUI-L1','Ada','Örnek'),('H2RUI-L2','Baran','Örnek')
  RETURNING employee_id,employee_no
 ) INSERT INTO demo_h2r.people SELECT employee_id,employee_no IN ('H2RUI-01','H2RUI-02') FROM ins;
 INSERT INTO hr.employment(employee_id,hired_on)
 SELECT employee_id,CURRENT_DATE-90 FROM demo_h2r.people;
 INSERT INTO hr.assignment(employment_id,department_id,position_id,starts_on)
 SELECT j.employment_id,d,manager_position,
        CURRENT_DATE-(CASE e.employee_no WHEN 'H2RUI-L1' THEN 60 ELSE 30 END)
 FROM hr.employment j JOIN core.employee e USING(employee_id)
 JOIN demo_h2r.people x USING(employee_id) WHERE NOT x.may_assign;
END $$;

CREATE VIEW demo_h2r.model AS SELECT
 CURRENT_DATE::text AS today, (CURRENT_DATE-10)::text AS example_date,
 coalesce((SELECT json_agg(json_build_object('id',e.employee_id,'label',concat_ws(' ',e.first_name,e.last_name),'code',e.employee_no,'hired',j.hired_on) ORDER BY e.employee_no)
 FROM core.employee e JOIN hr.employment j USING(employee_id) JOIN demo_h2r.people x USING(employee_id)
 WHERE x.may_assign AND e.is_active AND j.status='ACTIVE' AND j.left_on IS NULL),'[]') AS employees,
 coalesce((SELECT json_agg(json_build_object('id',d.department_id,'label',d.department_name) ORDER BY d.department_code)
 FROM core.department d WHERE d.is_active),'[]') AS departments,
 coalesce((SELECT json_agg(json_build_object('id',p.position_id,'label',p.position_title) ORDER BY p.position_code)
 FROM hr.position p JOIN demo_h2r.positions x USING(position_id) WHERE p.is_active),'[]') AS positions,
 coalesce((SELECT json_agg(json_build_object('id',a.assignment_id,'label',concat_ws(' ',e.first_name,e.last_name),'start',a.starts_on,'end',a.ends_on) ORDER BY e.employee_no,a.starts_on)
 FROM hr.assignment a JOIN hr.employment j USING(employment_id) JOIN core.employee e USING(employee_id)
 JOIN demo_h2r.people x USING(employee_id) WHERE NOT x.may_assign AND e.is_active),'[]') AS managers,
 coalesce((SELECT json_agg(json_build_object('employee',j.employee_id,'position',p.position_title,'department',CASE WHEN a.ends_on IS NULL THEN d.department_name
                        ELSE coalesce(h.department_name,d.department_name) END,
 'manager',CASE WHEN b.employee_id IS NULL THEN NULL ELSE concat_ws(' ',b.first_name,b.last_name) END,'start',a.starts_on,'end',a.ends_on)
 ORDER BY a.starts_on DESC,a.assignment_id DESC)
 FROM hr.assignment a JOIN hr.employment j USING(employment_id) JOIN demo_h2r.people x USING(employee_id)
 JOIN core.department d USING(department_id) JOIN hr.position p USING(position_id)
 LEFT JOIN demo_h2r.assignment_department_label h USING (assignment_id)
 LEFT JOIN hr.assignment s ON s.assignment_id=a.supervisor_assignment_id
 LEFT JOIN hr.employment mj ON mj.employment_id=s.employment_id
 LEFT JOIN core.employee b ON b.employee_id=mj.employee_id WHERE x.may_assign),'[]') AS history;
COMMIT;
