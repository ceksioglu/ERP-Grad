-- Only successful temporary status changes create events. Historical periods are not backfilled.
CREATE TABLE hr.employment_status_event (
    status_event_id   INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    employment_id     INTEGER NOT NULL REFERENCES hr.employment,
    actor_employee_id INTEGER NOT NULL REFERENCES core.employee,
    occurred_at       TIMESTAMP WITH TIME ZONE NOT NULL,
    previous_status   VARCHAR(12) NOT NULL,
    new_status        VARCHAR(12) NOT NULL,
    CONSTRAINT employment_status_event_transition CHECK (
        (previous_status = 'ACTIVE' AND new_status IN ('ON_LEAVE', 'SUSPENDED')) OR
        (previous_status IN ('ON_LEAVE', 'SUSPENDED') AND new_status = 'ACTIVE')
    )
);

CREATE INDEX ix_employment_status_event_period_order
    ON hr.employment_status_event (employment_id, occurred_at DESC, status_event_id DESC);
CREATE INDEX ix_employment_status_event_actor
    ON hr.employment_status_event (actor_employee_id);

-- The log follows the same database immutability rule as other posted records.
CREATE TRIGGER keep_employment_status_event
BEFORE UPDATE OR DELETE OR TRUNCATE ON hr.employment_status_event
FOR EACH STATEMENT EXECUTE FUNCTION core.block_change();
