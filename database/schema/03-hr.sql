-- Hire to Retire: employment periods, department assignments and salaries. Install after 01-core.sql.
SET client_encoding = 'UTF8';

BEGIN;

-- Lets the constraints below compare employees and date ranges together.
CREATE EXTENSION IF NOT EXISTS btree_gist;

CREATE SCHEMA hr;

-- One row per period of employment. A rehire adds a row. left_on is the last working day.
CREATE TABLE hr.employment (
    employment_id  INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    employee_id    INTEGER NOT NULL REFERENCES core.employee,
    hired_on       DATE    NOT NULL,
    left_on        DATE,
    leaving_reason VARCHAR(12) CHECK (leaving_reason IN ('RESIGNED', 'RETIRED', 'TERMINATED', 'OTHER')),
    CONSTRAINT employment_dates CHECK (left_on >= hired_on),
    CONSTRAINT leaving_has_reason CHECK ((left_on IS NULL) = (leaving_reason IS NULL)),
    CONSTRAINT employment_no_overlap
        EXCLUDE USING gist (employee_id WITH =, daterange(hired_on, left_on, '[]') WITH &&)
);

-- ends_on is the last day in the department. An open assignment has none.
CREATE TABLE hr.assignment (
    assignment_id INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    employment_id INTEGER      NOT NULL REFERENCES hr.employment,
    department_id INTEGER      NOT NULL REFERENCES core.department,
    job_title     VARCHAR(100) NOT NULL,
    starts_on     DATE         NOT NULL,
    ends_on       DATE,
    CONSTRAINT assignment_dates CHECK (ends_on >= starts_on),
    CONSTRAINT assignment_no_overlap
        EXCLUDE USING gist (employment_id WITH =, daterange(starts_on, ends_on, '[]') WITH &&)
);

CREATE INDEX ix_assignment_department ON hr.assignment (department_id);

-- The latest row that has started is the current salary.
CREATE TABLE hr.salary (
    employment_id  INTEGER       NOT NULL REFERENCES hr.employment,
    starts_on      DATE          NOT NULL,
    monthly_salary NUMERIC(12,2) NOT NULL CHECK (monthly_salary >= 0 AND monthly_salary <> 'NaN'),
    PRIMARY KEY (employment_id, starts_on)
);

COMMIT;
