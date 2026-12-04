-- Tests for 03-hr.sql. Run with psql. Everything is rolled back.
BEGIN;
\ir helpers.sql

DO $$
DECLARE
    person INTEGER;
    job INTEGER;
    department INTEGER;
    clerk INTEGER;
    employment_sql TEXT := 'INSERT INTO hr.employment (employee_id, hired_on, left_on, leaving_reason) VALUES (%s, %L, %L, %L)';
    assignment_sql TEXT := 'INSERT INTO hr.assignment (employment_id, department_id, position_id, starts_on, ends_on) SELECT %s, %s, position_id, %L, %L FROM hr.position WHERE position_code = ''TEST-1''';
BEGIN
    INSERT INTO core.employee (employee_no, first_name, last_name) VALUES ('TEST-1', 'Test', 'Employee') RETURNING employee_id INTO person;
    INSERT INTO core.department (department_code, department_name) VALUES ('TEST-1', 'Test department') RETURNING department_id INTO department;

    -- Employment: leave, then rehire
    INSERT INTO hr.employment (employee_id, hired_on) VALUES (person, '2026-01-01') RETURNING employment_id INTO job;
    PERFORM pg_temp.must_fail('employment_no_overlap', format(employment_sql, person, '2026-06-01', NULL, NULL));
    PERFORM pg_temp.must_fail('leaving_has_reason', format('UPDATE hr.employment SET left_on = ''2026-03-31'', status = ''TERMINATED'' WHERE employment_id = %s', job));
    PERFORM pg_temp.must_fail('employment_dates', format('UPDATE hr.employment SET left_on = ''2025-12-31'', leaving_reason = ''OTHER'', status = ''TERMINATED'' WHERE employment_id = %s', job));
    PERFORM pg_temp.must_fail('leaving_has_status', format('UPDATE hr.employment SET left_on = ''2026-03-31'', leaving_reason = ''RESIGNED'' WHERE employment_id = %s', job));
    PERFORM pg_temp.must_fail('retired_has_reason', format('UPDATE hr.employment SET left_on = ''2026-03-31'', leaving_reason = ''RESIGNED'', status = ''RETIRED'' WHERE employment_id = %s', job));
    UPDATE hr.employment SET status = 'ON_LEAVE' WHERE employment_id = job;
    UPDATE hr.employment SET left_on = '2026-03-31', leaving_reason = 'RESIGNED', status = 'TERMINATED' WHERE employment_id = job;
    PERFORM pg_temp.must_fail('employment_no_overlap', format(employment_sql, person, '2026-03-31', NULL, NULL));
    INSERT INTO hr.employment (employee_id, hired_on) VALUES (person, '2026-04-01') RETURNING employment_id INTO job;

    INSERT INTO hr.position (position_code, position_title) VALUES ('TEST-1', 'Clerk') RETURNING position_id INTO clerk;
    PERFORM pg_temp.must_fail('department_not_own_parent', format('UPDATE core.department SET parent_department_id = department_id WHERE department_id = %s', department));

    -- Assignments: transfer, then leave on the day the new one starts
    INSERT INTO hr.assignment (employment_id, department_id, position_id, starts_on) VALUES (job, department, clerk, '2026-04-01');
    PERFORM pg_temp.must_fail('assignment_not_own_supervisor', format('UPDATE hr.assignment SET supervisor_assignment_id = assignment_id WHERE employment_id = %s', job));
    PERFORM pg_temp.must_fail('assignment_no_overlap', format(assignment_sql, job, department, '2026-05-01', NULL));
    UPDATE hr.assignment SET ends_on = '2026-04-30' WHERE employment_id = job;
    PERFORM pg_temp.must_fail('assignment_no_overlap', format(assignment_sql, job, department, '2026-04-10', '2026-04-20'));
    PERFORM pg_temp.must_fail('assignment_dates', format(assignment_sql, job, department, '2026-05-02', '2026-05-01'));
    INSERT INTO hr.assignment (employment_id, department_id, position_id, starts_on, ends_on) VALUES (job, department, clerk, '2026-05-01', '2026-05-01');

    -- Salaries
    INSERT INTO hr.salary (employment_id, starts_on, monthly_salary) VALUES (job, '2026-04-01', 40000);
    PERFORM pg_temp.must_fail('salary_pkey', format('INSERT INTO hr.salary VALUES (%s, ''2026-04-01'', 45000)', job));
    PERFORM pg_temp.must_fail('salary_monthly_salary_check', format('INSERT INTO hr.salary VALUES (%s, ''2026-05-01'', ''NaN'')', job));

    RAISE NOTICE 'HR tests passed';
END;
$$;

ROLLBACK;
