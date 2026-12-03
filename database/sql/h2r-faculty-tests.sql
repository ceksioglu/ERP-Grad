-- Runs after h2r-faculty-extension.sql. No test rows are retained.
BEGIN;
DO $$
DECLARE
    supervisor integer; staff integer; dep_sales integer; dep_stock integer;
    leader_pos bigint; clerk_pos bigint; sa bigint; a bigint;
BEGIN
    SELECT department_id INTO STRICT dep_sales FROM public.department WHERE department_code='SAT';
    SELECT department_id INTO STRICT dep_stock FROM public.department WHERE department_code='DEP';
    UPDATE public.department SET parent_department_id=dep_sales WHERE department_id=dep_stock;
    BEGIN
        UPDATE public.department SET parent_department_id=department_id WHERE department_id=dep_sales;
        RAISE EXCEPTION 'Self-parent was accepted';
    EXCEPTION WHEN check_violation THEN NULL; END;

    INSERT INTO hr.position(position_code,position_title) VALUES ('TEST-LEAD','Test supervisor') RETURNING position_id INTO leader_pos;
    INSERT INTO hr.position(position_code,position_title) VALUES ('TEST-STOCK','Test warehouse clerk') RETURNING position_id INTO clerk_pos;
    INSERT INTO public.employee(employee_no, first_name,last_name,job_title,hire_date)
    VALUES ('H2R-LEAD','Test','Lead','Leader',CURRENT_DATE-30) RETURNING employee_id INTO supervisor;
    INSERT INTO public.employee(employee_no, first_name,last_name,job_title,hire_date,email)
    VALUES ('H2R-STAFF','Test','Staff','Clerk',CURRENT_DATE-20,'h2r-test@example.invalid') RETURNING employee_id INTO staff;

    PERFORM hr.assign_position(supervisor,dep_sales,leader_pos,CURRENT_DATE-25);
    SELECT assignment_id INTO STRICT sa FROM hr.employee_assignment WHERE employee_id=supervisor;
    PERFORM hr.assign_position(staff,dep_stock,clerk_pos,CURRENT_DATE-15,sa);
    SELECT assignment_id INTO STRICT a FROM hr.employee_assignment WHERE employee_id=staff;
    IF NOT EXISTS (
        SELECT 1 FROM hr.assignment_directory x JOIN public.department d USING (department_id)
        WHERE x.assignment_id=a AND x.position_id=clerk_pos AND x.supervisor_assignment_id=sa
        AND d.parent_department_id=dep_sales AND x.end_date IS NULL
    ) THEN RAISE EXCEPTION 'Position, supervisor or department hierarchy missing'; END IF;
    BEGIN
        UPDATE hr.employee_assignment SET supervisor_assignment_id=assignment_id WHERE assignment_id=a;
        RAISE EXCEPTION 'Self-supervision was accepted';
    EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN
        INSERT INTO hr.employee_assignment(employee_id, department_id, position_id, role_title, starts_on)
        VALUES (staff,dep_stock,clerk_pos,'Test extra assignment',CURRENT_DATE-9);
        RAISE EXCEPTION 'Two open assignments were accepted';
    EXCEPTION WHEN unique_violation THEN NULL; END;
    BEGIN
        UPDATE hr.employee_assignment SET position_id=-1 WHERE assignment_id=a;
        RAISE EXCEPTION 'Unknown position was accepted';
    EXCEPTION WHEN foreign_key_violation THEN NULL; END;
    BEGIN
        UPDATE hr.employee_assignment SET supervisor_assignment_id=-1 WHERE assignment_id=a;
        RAISE EXCEPTION 'Unknown supervisor was accepted';
    EXCEPTION WHEN foreign_key_violation THEN NULL; END;
    PERFORM hr.assign_position(staff,dep_sales,clerk_pos,CURRENT_DATE-8,sa);
    IF NOT EXISTS (SELECT 1 FROM hr.assignment_directory
                   WHERE assignment_id=a AND end_date=CURRENT_DATE-9) THEN
        RAISE EXCEPTION 'Historical inclusive/exclusive date mapping incorrect'; END IF;

    UPDATE public.employee SET employment_status='on_leave' WHERE employee_id=staff;
    IF NOT EXISTS (SELECT 1 FROM hr.employee_assignment WHERE employee_id=staff AND ends_before IS NULL)
       OR NOT EXISTS (SELECT 1 FROM public.employee WHERE employee_id=staff AND NOT is_active)
    THEN RAISE EXCEPTION 'Leave must retain assignment and block activity'; END IF;
    BEGIN
        UPDATE public.employee SET employment_status='retired', termination_date=CURRENT_DATE-21 WHERE employee_id=staff;
        RAISE EXCEPTION 'Termination earlier than hire was accepted';
    EXCEPTION WHEN check_violation THEN NULL; END;
    PERFORM hr.separate_employee(staff,CURRENT_DATE-2,'RETIRED');
    IF NOT EXISTS (SELECT 1 FROM hr.employee_directory
                   WHERE employee_id=staff AND employee_code='H2R-STAFF'
                   AND work_email='h2r-test@example.invalid' AND employment_status='retired'
                   AND termination_date=CURRENT_DATE-2)
       OR EXISTS (SELECT 1 FROM hr.employee_assignment WHERE employee_id=staff AND ends_before IS NULL)
    THEN RAISE EXCEPTION 'Retirement or canonical master mapping incorrect'; END IF;
    RAISE NOTICE 'PASS: H2R department, position, supervisor, dates, leave and retirement';
END $$;
ROLLBACK;
