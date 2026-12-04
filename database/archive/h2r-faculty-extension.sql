-- Apply after h2r-prototype.sql. Compatible adaptation of the instructor's H2R model.
-- public.employee and public.department retain their existing primary keys and cross-module references.
BEGIN;

ALTER TABLE public.department
    ADD COLUMN parent_department_id integer REFERENCES public.department(department_id) ON DELETE RESTRICT,
    ADD CONSTRAINT h2r_department_not_own_parent CHECK (parent_department_id IS DISTINCT FROM department_id);

ALTER TABLE public.employee ADD COLUMN employment_status varchar(20), ADD COLUMN termination_date date;
UPDATE public.employee e SET
    employment_status = CASE WHEN s.employee_id IS NOT NULL THEN
       CASE WHEN s.reason_code = 'RETIRED' THEN 'retired' ELSE 'terminated' END
       WHEN e.is_active THEN 'active' ELSE 'inactive' END,
    termination_date = s.effective_on
FROM public.employee seed LEFT JOIN hr.employee_separation s ON s.employee_id = seed.employee_id
WHERE e.employee_id = seed.employee_id;
ALTER TABLE public.employee
    ALTER COLUMN employment_status SET DEFAULT 'active',
    ALTER COLUMN employment_status SET NOT NULL,
    ADD CONSTRAINT h2r_employee_status CHECK
        (employment_status IN ('active','on_leave','suspended','terminated','retired','inactive')),
    ADD CONSTRAINT h2r_employee_status_active CHECK (is_active = (employment_status = 'active')),
    ADD CONSTRAINT h2r_employee_dates CHECK (termination_date IS NULL OR termination_date >= hire_date),
    ADD CONSTRAINT h2r_employee_end_status CHECK
        ((employment_status IN ('terminated','retired')) = (termination_date IS NOT NULL));

-- Keep existing integrations that insert or toggle is_active working.
-- An inactive legacy row has no known reason; do not invent a termination date.
CREATE FUNCTION hr.sync_employee_activity() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP = 'INSERT' THEN
        IF NEW.employment_status = 'active' AND NOT NEW.is_active THEN
            NEW.employment_status := 'inactive';
        ELSE
            NEW.is_active := NEW.employment_status = 'active';
        END IF;
    ELSIF NEW.employment_status IS DISTINCT FROM OLD.employment_status THEN
        NEW.is_active := NEW.employment_status = 'active';
    ELSIF NEW.is_active IS DISTINCT FROM OLD.is_active THEN
        IF OLD.employment_status IN ('terminated','retired') THEN
            RAISE EXCEPTION USING ERRCODE = '23514', MESSAGE = 'Separated employee cannot be reactivated as a legacy toggle';
        END IF;
        NEW.employment_status := CASE WHEN NEW.is_active THEN 'active' ELSE 'inactive' END;
    END IF;
    IF TG_OP = 'UPDATE' AND OLD.employment_status IN ('terminated','retired')
       AND NEW.employment_status NOT IN ('terminated','retired') THEN
        RAISE EXCEPTION USING ERRCODE = '23514', MESSAGE = 'Separated employee cannot be reactivated';
    END IF;
    RETURN NEW;
END;
$$;
CREATE TRIGGER h2r_sync_employee_activity
BEFORE INSERT OR UPDATE OF employment_status, is_active ON public.employee
FOR EACH ROW EXECUTE FUNCTION hr.sync_employee_activity();

CREATE TABLE hr.position (
    position_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    position_code varchar(20) NOT NULL UNIQUE CHECK (btrim(position_code) <> ''),
    position_title varchar(150) NOT NULL CHECK (btrim(position_title) <> ''),
    description text,
    is_active boolean NOT NULL DEFAULT true
);

-- Retain existing free-text assignment titles and use a stable catalog row for them.
CREATE FUNCTION hr.position_for_legacy_title(p_title text) RETURNS bigint
LANGUAGE plpgsql AS $$
DECLARE resolved bigint;
BEGIN
    IF p_title IS NULL OR btrim(p_title) = '' OR length(p_title) > 100 THEN
        RAISE EXCEPTION USING ERRCODE = '23514', MESSAGE = 'Role title is required and must fit the shared employee master';
    END IF;
    SELECT position_id INTO resolved FROM hr.position
    WHERE position_title = p_title AND is_active ORDER BY position_id LIMIT 1;
    IF FOUND THEN RETURN resolved; END IF;
    INSERT INTO hr.position(position_code, position_title)
        VALUES ('L-' || left(md5(p_title),18), p_title)
    ON CONFLICT (position_code) DO NOTHING;
    SELECT position_id INTO STRICT resolved FROM hr.position
    WHERE position_code = 'L-' || left(md5(p_title),18) AND position_title = p_title;
    RETURN resolved;
END;
$$;
ALTER TABLE hr.employee_assignment
    ADD COLUMN position_id bigint REFERENCES hr.position(position_id) ON DELETE RESTRICT,
    ADD COLUMN supervisor_assignment_id bigint REFERENCES hr.employee_assignment(assignment_id) ON DELETE RESTRICT,
    ADD CONSTRAINT h2r_assignment_not_own_supervisor CHECK (supervisor_assignment_id IS DISTINCT FROM assignment_id);
UPDATE hr.employee_assignment SET position_id = hr.position_for_legacy_title(role_title);
ALTER TABLE hr.employee_assignment ALTER COLUMN position_id SET NOT NULL;
CREATE INDEX h2r_assignment_position ON hr.employee_assignment(position_id);
CREATE INDEX h2r_assignment_supervisor ON hr.employee_assignment(supervisor_assignment_id)
    WHERE supervisor_assignment_id IS NOT NULL;

CREATE FUNCTION hr.assign_position(p_employee integer, p_department integer, p_position bigint,
                                  p_on date, p_supervisor_assignment bigint DEFAULT NULL)
RETURNS void LANGUAGE plpgsql AS $$
DECLARE e public.employee%ROWTYPE; a hr.employee_assignment%ROWTYPE; title text;
BEGIN
    SELECT * INTO STRICT e FROM public.employee WHERE employee_id = p_employee FOR UPDATE;
    IF NOT e.is_active OR EXISTS (SELECT 1 FROM hr.employee_separation WHERE employee_id = p_employee)
       OR p_on IS NULL OR p_on < e.hire_date OR p_on > CURRENT_DATE THEN
        RAISE EXCEPTION 'Invalid assignment date or inactive employee';
    END IF;
    PERFORM 1 FROM public.department WHERE department_id = p_department AND is_active;
    IF NOT FOUND THEN RAISE EXCEPTION 'Department is not active'; END IF;
    SELECT position_title INTO title FROM hr.position WHERE position_id = p_position AND is_active;
    IF NOT FOUND THEN RAISE EXCEPTION 'Position is not active'; END IF;
    IF length(title) > 100 THEN
        RAISE EXCEPTION 'Position title exceeds shared employee master length';
    END IF;
    IF p_supervisor_assignment IS NOT NULL AND NOT EXISTS (
        SELECT 1 FROM hr.employee_assignment s
        WHERE s.assignment_id = p_supervisor_assignment AND s.employee_id <> p_employee
          AND s.starts_on <= p_on AND (s.ends_before IS NULL OR s.ends_before > p_on)
    ) THEN RAISE EXCEPTION 'Supervisor must be a different employee with an assignment covering that date'; END IF;
    SELECT * INTO a FROM hr.employee_assignment WHERE employee_id = p_employee AND ends_before IS NULL;
    IF FOUND THEN
        IF p_on <= a.starts_on THEN RAISE EXCEPTION 'Transfer must follow the current assignment start'; END IF;
        UPDATE hr.employee_assignment SET ends_before = p_on WHERE assignment_id = a.assignment_id;
    END IF;
    IF EXISTS (SELECT 1 FROM hr.employee_assignment
               WHERE employee_id = p_employee AND (ends_before IS NULL OR ends_before > p_on)) THEN
        RAISE EXCEPTION 'New assignment overlaps employee assignment history';
    END IF;
    INSERT INTO hr.employee_assignment(employee_id, department_id, role_title, starts_on, position_id, supervisor_assignment_id)
    VALUES (p_employee, p_department, title, p_on, p_position, p_supervisor_assignment);
    UPDATE public.employee SET job_title = title WHERE employee_id = p_employee;
END;
$$;

-- Preserve the signature used by the accepted project branch.
CREATE OR REPLACE FUNCTION hr.assign_employee(p_employee integer, p_department integer, p_title text, p_on date)
RETURNS void LANGUAGE plpgsql AS $$
BEGIN
    PERFORM hr.assign_position(p_employee, p_department, hr.position_for_legacy_title(p_title), p_on);
END;
$$;

CREATE OR REPLACE FUNCTION hr.separate_employee(p_employee integer, p_on date, p_reason text)
RETURNS void LANGUAGE plpgsql AS $$
DECLARE e public.employee%ROWTYPE; a hr.employee_assignment%ROWTYPE;
BEGIN
    SELECT * INTO STRICT e FROM public.employee WHERE employee_id = p_employee FOR UPDATE;
    SELECT * INTO STRICT a FROM hr.employee_assignment WHERE employee_id = p_employee AND ends_before IS NULL;
    IF e.employment_status NOT IN ('active','on_leave','suspended')
       OR p_on IS NULL OR p_on <= a.starts_on OR p_on > CURRENT_DATE THEN
        RAISE EXCEPTION 'Invalid separation date or inactive employee';
    END IF;
    INSERT INTO hr.employee_separation(employee_id, effective_on, reason_code) VALUES (p_employee, p_on, p_reason);
    UPDATE hr.employee_assignment SET ends_before = p_on WHERE assignment_id = a.assignment_id;
    UPDATE public.employee
       SET employment_status = CASE WHEN p_reason = 'RETIRED' THEN 'retired' ELSE 'terminated' END,
           termination_date = p_on
    WHERE employee_id = p_employee;
END;
$$;

-- Instructor's read vocabulary, backed by the ERP's canonical shared master columns.
CREATE VIEW hr.employee_directory AS
SELECT employee_id, employee_no AS employee_code, first_name, last_name, email AS work_email,
       hire_date, termination_date, employment_status
FROM public.employee;

-- Faculty end_date is inclusive; the operational boundary remains exclusive.
CREATE VIEW hr.assignment_directory AS
SELECT assignment_id, employee_id, department_id, position_id, supervisor_assignment_id,
       starts_on AS start_date, ends_before - 1 AS end_date
FROM hr.employee_assignment;
COMMIT;
