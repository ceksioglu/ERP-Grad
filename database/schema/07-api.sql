-- Used by the backend only. Install after 01-core.
CREATE SCHEMA api;

-- Responses to posting requests (ship, receive, pay, ...), kept by their Idempotency-Key header.
-- The backend saves a row in the same transaction as the document it posts, so a retried request
-- with the same key gets the saved response and posts nothing new. Failed requests save nothing.
CREATE TABLE api.idempotency_key (
    key             UUID        PRIMARY KEY,
    request_hash    BYTEA       NOT NULL,  -- SHA-256 of the command's type, the caller's employee id and the command
    response_status SMALLINT    NOT NULL,
    response_body   JSONB,                 -- NULL when the response has no body
    created_at      TIMESTAMPTZ NOT NULL DEFAULT now(),
    created_by      INTEGER     NOT NULL REFERENCES core.employee,
    CONSTRAINT idempotency_request_hash_is_sha256 CHECK (octet_length(request_hash) = 32),
    CONSTRAINT idempotency_response_is_success CHECK (response_status BETWEEN 200 AND 299)
);

CREATE INDEX ix_idempotency_key_employee ON api.idempotency_key (created_by);
