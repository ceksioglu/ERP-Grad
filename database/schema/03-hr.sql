-- Hire to Retire: employment periods, positions, department assignments and salaries. Install after 01-core.sql.
CREATE SCHEMA hr;

-- One row per period of employment. A rehire adds a row. left_on is the last working day.
CREATE TABLE hr.employment (
    employment_id  INTEGER     GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    employee_id    INTEGER     NOT NULL REFERENCES core.employee,
    hired_on       DATE        NOT NULL,
    left_on        DATE,
    status         VARCHAR(12) NOT NULL DEFAULT 'ACTIVE'
                   CHECK (status IN ('ACTIVE', 'ON_LEAVE', 'SUSPENDED', 'TERMINATED', 'RETIRED')),
    leaving_reason VARCHAR(12) CHECK (leaving_reason IN ('RESIGNED', 'RETIRED', 'TERMINATED', 'OTHER')),
    CONSTRAINT employment_dates CHECK (left_on >= hired_on),
    CONSTRAINT leaving_has_reason CHECK ((left_on IS NULL) = (leaving_reason IS NULL)),
    CONSTRAINT leaving_has_status CHECK ((left_on IS NOT NULL) = (status IN ('TERMINATED', 'RETIRED'))),
    CONSTRAINT retired_has_reason CHECK ((status = 'RETIRED') = (leaving_reason IS NOT DISTINCT FROM 'RETIRED')),
    CONSTRAINT employment_no_overlap
        EXCLUDE USING gist (employee_id WITH =, daterange(hired_on, left_on, '[]') WITH &&)
);

CREATE TABLE hr.position (
    position_id    INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    position_code  VARCHAR(20)  NOT NULL UNIQUE,
    position_title VARCHAR(150) NOT NULL,
    description    TEXT,
    is_active      BOOLEAN      NOT NULL DEFAULT TRUE
);

-- ends_on is the last day in the department. An open assignment has none.
-- The supervisor is another person's assignment, so history stays correct when people move.
CREATE TABLE hr.assignment (
    assignment_id            INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    employment_id            INTEGER NOT NULL REFERENCES hr.employment,
    department_id            INTEGER NOT NULL REFERENCES core.department,
    position_id              INTEGER NOT NULL REFERENCES hr.position,
    supervisor_assignment_id INTEGER REFERENCES hr.assignment,
    starts_on                DATE    NOT NULL,
    ends_on                  DATE,
    CONSTRAINT assignment_not_own_supervisor CHECK (supervisor_assignment_id <> assignment_id),
    CONSTRAINT assignment_dates CHECK (ends_on >= starts_on),
    CONSTRAINT assignment_no_overlap
        EXCLUDE USING gist (employment_id WITH =, daterange(starts_on, ends_on, '[]') WITH &&)
);

CREATE INDEX ix_assignment_department ON hr.assignment (department_id);
CREATE INDEX ix_assignment_position ON hr.assignment (position_id);
CREATE INDEX ix_assignment_supervisor ON hr.assignment (supervisor_assignment_id);

-- The latest row that has started is the current salary.
CREATE TABLE hr.salary (
    employment_id  INTEGER       NOT NULL REFERENCES hr.employment,
    starts_on      DATE          NOT NULL,
    monthly_salary NUMERIC(12,2) NOT NULL CHECK (monthly_salary >= 0 AND monthly_salary <> 'NaN'),
    PRIMARY KEY (employment_id, starts_on)
);
