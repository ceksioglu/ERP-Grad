-- Smoke/regression test. Run after db_init.sql and h2r-prototype.sql.
-- Rolls back all test records. No existing sample rows are changed.
BEGIN;
DO $$
DECLARE e integer; sales integer; warehouse integer; rejected boolean;
BEGIN
    SELECT department_id INTO STRICT sales FROM public.department WHERE department_code='SAT';
    SELECT department_id INTO STRICT warehouse FROM public.department WHERE department_code='DEP';
    INSERT INTO public.employee(employee_no, first_name, last_name, job_title, hire_date)
    VALUES ('H2R-T01','Test','Employee','Sales Assistant',CURRENT_DATE-10) RETURNING employee_id INTO e;
    PERFORM hr.assign_employee(e,sales,'Sales Assistant',CURRENT_DATE-10);
    IF NOT EXISTS (SELECT 1 FROM hr.current_employee_assignment WHERE employee_id=e AND department_id=sales)
       THEN RAISE EXCEPTION 'Hire/assign failed'; END IF;
    rejected := false;
    BEGIN
        PERFORM hr.assign_employee(e,warehouse,'Warehouse Clerk',CURRENT_DATE-10);
    EXCEPTION WHEN raise_exception THEN rejected := true; END;
    IF NOT rejected THEN RAISE EXCEPTION 'Same-day transfer should fail'; END IF;
    PERFORM hr.assign_employee(e,warehouse,'Warehouse Clerk',CURRENT_DATE-5);
    IF NOT EXISTS (SELECT 1 FROM hr.employee_assignment WHERE employee_id=e AND department_id=sales AND ends_before=CURRENT_DATE-5)
       OR NOT EXISTS (SELECT 1 FROM hr.current_employee_assignment WHERE employee_id=e AND department_id=warehouse)
       THEN RAISE EXCEPTION 'Transfer failed'; END IF;
    PERFORM hr.separate_employee(e,CURRENT_DATE-1,'RETIRED');
    IF NOT EXISTS (SELECT 1 FROM public.employee WHERE employee_id=e AND NOT is_active)
       OR EXISTS (SELECT 1 FROM hr.current_employee_assignment WHERE employee_id=e)
       OR NOT EXISTS (SELECT 1 FROM hr.employee_separation WHERE employee_id=e AND reason_code='RETIRED')
       THEN RAISE EXCEPTION 'Separation failed'; END IF;
    rejected := false;
    BEGIN
        PERFORM hr.assign_employee(e,sales,'Sales Assistant',CURRENT_DATE);
    EXCEPTION WHEN raise_exception THEN rejected := true; END;
    IF NOT rejected THEN RAISE EXCEPTION 'Separated employee should not be reassigned'; END IF;
END; $$;
ROLLBACK;
