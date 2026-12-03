-- ERP-Grad H2R prototype. Run after database/sql/db_init.sql.
-- End dates are exclusive. Existing employee and department IDs stay canonical.
BEGIN;
CREATE SCHEMA hr;

CREATE TABLE hr.employee_assignment (
    assignment_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    employee_id integer NOT NULL REFERENCES public.employee(employee_id),
    department_id integer NOT NULL REFERENCES public.department(department_id),
    role_title text NOT NULL CHECK (btrim(role_title) <> ''),
    starts_on date NOT NULL,
    ends_before date,
    CHECK (ends_before IS NULL OR ends_before > starts_on)
);
CREATE UNIQUE INDEX employee_one_open_assignment
    ON hr.employee_assignment (employee_id) WHERE ends_before IS NULL;
CREATE INDEX employee_assignment_history
    ON hr.employee_assignment (employee_id, starts_on);
CREATE TABLE hr.employee_separation (
    employee_id integer PRIMARY KEY REFERENCES public.employee(employee_id),
    effective_on date NOT NULL,
    reason_code text NOT NULL CHECK (reason_code IN ('RESIGNED','RETIRED','TERMINATED','OTHER'))
);

-- Assign an existing/new employee to a department; close their old assignment on transfer.
CREATE FUNCTION hr.assign_employee(p_employee integer, p_department integer, p_title text, p_on date)
RETURNS void LANGUAGE plpgsql AS $$
DECLARE e public.employee%ROWTYPE; a hr.employee_assignment%ROWTYPE;
BEGIN
    SELECT * INTO STRICT e FROM public.employee WHERE employee_id = p_employee FOR UPDATE;
    IF NOT e.is_active OR EXISTS (SELECT 1 FROM hr.employee_separation WHERE employee_id = p_employee)
       OR p_on IS NULL OR p_on < e.hire_date OR p_on > CURRENT_DATE THEN
        RAISE EXCEPTION 'Invalid assignment date or inactive employee';
    END IF;
    PERFORM 1 FROM public.department WHERE department_id = p_department AND is_active;
    IF NOT FOUND THEN RAISE EXCEPTION 'Department is not active'; END IF;
    SELECT * INTO a FROM hr.employee_assignment WHERE employee_id = p_employee AND ends_before IS NULL;
    IF FOUND THEN
        IF p_on <= a.starts_on THEN RAISE EXCEPTION 'Transfer must follow the current assignment start'; END IF;
        UPDATE hr.employee_assignment SET ends_before = p_on WHERE assignment_id = a.assignment_id;
    END IF;
    INSERT INTO hr.employee_assignment(employee_id, department_id, role_title, starts_on)
    VALUES (p_employee, p_department, p_title, p_on);
    UPDATE public.employee SET job_title = p_title WHERE employee_id = p_employee;
END; $$;

-- Deactivate without deleting cross-cycle references in P2P and O2C.
CREATE FUNCTION hr.separate_employee(p_employee integer, p_on date, p_reason text)
RETURNS void LANGUAGE plpgsql AS $$
DECLARE e public.employee%ROWTYPE; a hr.employee_assignment%ROWTYPE;
BEGIN
    SELECT * INTO STRICT e FROM public.employee WHERE employee_id = p_employee FOR UPDATE;
    SELECT * INTO STRICT a FROM hr.employee_assignment WHERE employee_id = p_employee AND ends_before IS NULL;
    IF NOT e.is_active OR p_on IS NULL OR p_on <= a.starts_on OR p_on > CURRENT_DATE THEN
        RAISE EXCEPTION 'Invalid separation date or inactive employee';
    END IF;
    INSERT INTO hr.employee_separation VALUES (p_employee, p_on, p_reason);
    UPDATE hr.employee_assignment SET ends_before = p_on WHERE assignment_id = a.assignment_id;
    UPDATE public.employee SET is_active = false WHERE employee_id = p_employee;
END; $$;

CREATE VIEW hr.current_employee_assignment AS
SELECT e.employee_id, e.employee_no, a.department_id, a.role_title, a.starts_on
FROM public.employee e
JOIN hr.employee_assignment a USING (employee_id)
WHERE e.is_active AND a.ends_before IS NULL;
COMMIT;
