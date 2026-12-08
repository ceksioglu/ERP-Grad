-- Sign-in accounts and roles, used by the backend only (ASP.NET Identity). Install after 01-core.
-- Generated once from Erp.Core's AuthDbContext, then given the employee link and the roles.
-- Like every other table, it changes only through a new file in database/migrations.
-- Identity's columns keep their meaning; the ones the backend doesn't use yet (email, phone_number,
-- two_factor_enabled, and the claim, login and token tables) stay so Identity works unchanged.
CREATE SCHEMA auth;

-- Fixed: one role per cycle, plus Admin. They're inserted at the end of this file.
CREATE TABLE auth.role (
    id                INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    name              VARCHAR(256) NOT NULL,
    normalized_name   VARCHAR(256) NOT NULL,  -- name in upper case, for lookups
    concurrency_stamp TEXT,
    CONSTRAINT role_normalized_name_key UNIQUE (normalized_name)
);

-- One account per employee; documents are recorded under the employee.
-- "user" is a reserved word: always write auth.user with its schema.
-- Changing the password, the roles or locking the account replaces security_stamp, which ends every
-- access token issued before (each token carries the stamp it was issued with).
CREATE TABLE auth.user (
    id                     INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    employee_id            INTEGER      NOT NULL UNIQUE REFERENCES core.employee,
    user_name              VARCHAR(256) NOT NULL,
    normalized_user_name   VARCHAR(256) NOT NULL,  -- user_name in upper case, for lookups
    email                  VARCHAR(256),
    normalized_email       VARCHAR(256),
    email_confirmed        BOOLEAN      NOT NULL,
    password_hash          TEXT         NOT NULL,
    security_stamp         TEXT         NOT NULL,
    concurrency_stamp      TEXT,
    phone_number           TEXT,
    phone_number_confirmed BOOLEAN      NOT NULL,
    two_factor_enabled     BOOLEAN      NOT NULL,
    lockout_end            TIMESTAMPTZ,            -- locked until then: after too many wrong passwords, or by an Admin
    lockout_enabled        BOOLEAN      NOT NULL,
    access_failed_count    INTEGER      NOT NULL,
    CONSTRAINT user_normalized_user_name_key UNIQUE (normalized_user_name)
);

CREATE INDEX ix_user_normalized_email ON auth.user (normalized_email);

CREATE TABLE auth.user_role (
    user_id INTEGER NOT NULL REFERENCES auth.user ON DELETE CASCADE,
    role_id INTEGER NOT NULL REFERENCES auth.role ON DELETE CASCADE,
    PRIMARY KEY (user_id, role_id)
);

CREATE INDEX ix_user_role_role ON auth.user_role (role_id);

CREATE TABLE auth.role_claim (
    id          INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    role_id     INTEGER NOT NULL REFERENCES auth.role ON DELETE CASCADE,
    claim_type  TEXT,
    claim_value TEXT
);

CREATE INDEX ix_role_claim_role ON auth.role_claim (role_id);

CREATE TABLE auth.user_claim (
    id          INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    user_id     INTEGER NOT NULL REFERENCES auth.user ON DELETE CASCADE,
    claim_type  TEXT,
    claim_value TEXT
);

CREATE INDEX ix_user_claim_user ON auth.user_claim (user_id);

CREATE TABLE auth.user_login (
    login_provider        TEXT    NOT NULL,
    provider_key          TEXT    NOT NULL,
    provider_display_name TEXT,
    user_id               INTEGER NOT NULL REFERENCES auth.user ON DELETE CASCADE,
    PRIMARY KEY (login_provider, provider_key)
);

CREATE INDEX ix_user_login_user ON auth.user_login (user_id);

CREATE TABLE auth.user_token (
    user_id        INTEGER NOT NULL REFERENCES auth.user ON DELETE CASCADE,
    login_provider TEXT    NOT NULL,
    name           TEXT    NOT NULL,
    value          TEXT,
    PRIMARY KEY (user_id, login_provider, name)
);

INSERT INTO auth.role (name, normalized_name, concurrency_stamp)
SELECT name, upper(name), gen_random_uuid()::text
FROM (VALUES ('Admin'), ('Sales'), ('Purchasing'), ('Production'), ('HR')) AS roles(name);
