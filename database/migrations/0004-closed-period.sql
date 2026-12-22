-- Postings can't be dated on or before the closed-period date (CORE-7, P-9), so what was reported for a closed period
-- doesn't change afterwards. Only an Admin moves the date, and only forward. Each move is a row: the latest is the date
-- in force. There is none until an Admin first sets it.
CREATE TABLE core.closed_period (
    closed_period_id INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    closed_through   DATE        NOT NULL UNIQUE,
    closed_by        INTEGER     NOT NULL REFERENCES core.employee,
    closed_at        TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX ix_closed_period_closer ON core.closed_period (closed_by);
