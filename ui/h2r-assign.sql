-- One transaction per HTTP request; this file installs no business-rule functions.
-- PR6 stores ends_on as the inclusive last day, so closing at date-1 preserves history.
BEGIN;
SELECT current_database() IN ('erp_grad_pr6_h2r_demo','erp_grad_pr6_h2r_verify', 'erp_grad_pr6_integrated_demo', 'erp_grad_pr6_integrated_verify') AS allowed \gset
\if :allowed
\else
  ROLLBACK;
  SELECT 'demo_only';
  \quit
\endif
SELECT coalesce((SELECT j.employment_id FROM hr.employment j
 JOIN core.employee e USING(employee_id) JOIN demo_h2r.people x USING(employee_id)
 WHERE j.employee_id=:'employee'::integer AND x.may_assign AND e.is_active
 AND j.status='ACTIVE' AND j.left_on IS NULL AND j.hired_on<=:'day'::date AND :'day'::date<=CURRENT_DATE
 FOR UPDATE OF j FOR SHARE OF e),0) AS employment_id \gset
SELECT :employment_id <> 0 AS valid_employee \gset
\if :valid_employee
\else
  ROLLBACK;
  SELECT 'employee_date';
  \quit
\endif
SELECT EXISTS (SELECT FROM core.department WHERE department_id=:'department'::integer AND is_active FOR SHARE)
 AND EXISTS (SELECT FROM hr.position p JOIN demo_h2r.positions x USING(position_id)
             WHERE p.position_id=:'position'::integer AND p.is_active FOR SHARE OF p) AS valid_selection \gset
\if :valid_selection
\else
  ROLLBACK;
  SELECT 'invalid_selection';
  \quit
\endif
SELECT (:'manager'::integer=0 OR EXISTS (
  SELECT FROM hr.assignment a JOIN hr.employment j USING(employment_id)
  JOIN core.employee e USING(employee_id) JOIN demo_h2r.people x USING(employee_id)
  WHERE a.assignment_id=:'manager'::integer AND NOT x.may_assign AND e.is_active
    AND j.status='ACTIVE' AND j.hired_on<=:'day'::date AND (j.left_on IS NULL OR j.left_on>=:'day'::date)
    AND a.starts_on<=:'day'::date AND (a.ends_on IS NULL OR a.ends_on>=:'day'::date)
  FOR SHARE OF a,j,e
 )) AS valid_manager \gset
\if :valid_manager
\else
  ROLLBACK;
  SELECT 'manager_date';
  \quit
\endif
SELECT NOT EXISTS (
 SELECT FROM hr.assignment WHERE employment_id=:employment_id
  AND (starts_on>=:'day'::date OR ends_on>=:'day'::date)
) AS valid_date \gset
\if :valid_date
\else
  ROLLBACK;
  SELECT 'date_order';
  \quit
\endif
UPDATE hr.assignment SET ends_on=:'day'::date-1
 WHERE employment_id=:employment_id AND ends_on IS NULL;
WITH created AS (
 INSERT INTO hr.assignment(employment_id,department_id,position_id,starts_on,supervisor_assignment_id)
 VALUES (:employment_id,:'department'::integer,:'position'::integer,:'day'::date,nullif(:'manager'::integer,0))
 RETURNING assignment_id,department_id
)
INSERT INTO demo_h2r.assignment_department_label(assignment_id,department_name)
 SELECT a.assignment_id,d.department_name FROM created a JOIN core.department d USING (department_id);
COMMIT;
SELECT 'assigned';
