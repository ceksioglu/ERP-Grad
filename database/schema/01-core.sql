-- Shared master data used by every module. Install first, on an empty database.
-- Lets constraints in other modules block overlapping date ranges.
CREATE EXTENSION IF NOT EXISTS btree_gist;

CREATE SCHEMA core;

-- Blocks changes to posted records. Attach it with a trigger.
CREATE FUNCTION core.block_change() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    RAISE EXCEPTION '% on %.% is not allowed', TG_OP, TG_TABLE_SCHEMA, TG_TABLE_NAME
        USING ERRCODE = 'check_violation', CONSTRAINT = 'posted_records_are_final';
END;
$$;

CREATE TABLE core.unit_of_measure (
    unit_code        VARCHAR(10) PRIMARY KEY,
    unit_name        VARCHAR(50) NOT NULL,
    allows_fractions BOOLEAN     NOT NULL
);

INSERT INTO core.unit_of_measure (unit_code, unit_name, allows_fractions) VALUES
    ('PIECE', 'Adet',       FALSE),
    ('PACK',  'Paket',      FALSE),
    ('SET',   'Takım',      FALSE),
    ('KG',    'Kilogram',   TRUE),
    ('LT',    'Litre',      TRUE),
    ('M',     'Metre',      TRUE),
    ('M2',    'Metrekare',  TRUE),
    ('M3',    'Metreküp',   TRUE);

CREATE TABLE core.item_category (
    category_code VARCHAR(20) PRIMARY KEY,
    category_name VARCHAR(60) NOT NULL
);

INSERT INTO core.item_category (category_code, category_name) VALUES
    ('RAW_MATERIAL',  'Hammadde'),
    ('SEMI_FINISHED', 'Yarı Mamul'),
    ('COMPONENT',     'Bileşen'),
    ('CONSUMABLE',    'Sarf Malzeme'),
    ('FINISHED_GOOD', 'Mamul');

CREATE TABLE core.department (
    department_id        INTEGER      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    department_code      VARCHAR(10)  NOT NULL UNIQUE,
    department_name      VARCHAR(100) NOT NULL UNIQUE,
    description          TEXT,
    location             VARCHAR(100),
    parent_department_id INTEGER      REFERENCES core.department,
    is_active            BOOLEAN      NOT NULL DEFAULT TRUE,
    CONSTRAINT department_not_own_parent CHECK (parent_department_id <> department_id)
);

CREATE INDEX ix_department_parent ON core.department (parent_department_id);

-- Who the person is. Employment dates, job titles, departments and salaries belong to hr.
CREATE TABLE core.employee (
    employee_id INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    employee_no VARCHAR(10) NOT NULL UNIQUE,
    first_name  VARCHAR(50) NOT NULL,
    last_name   VARCHAR(50) NOT NULL,
    email       VARCHAR(120) UNIQUE,
    phone       VARCHAR(20),
    is_active   BOOLEAN     NOT NULL DEFAULT TRUE
);

CREATE TABLE core.customer (
    customer_id    INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    customer_code  VARCHAR(10)  NOT NULL UNIQUE,
    customer_name  VARCHAR(150) NOT NULL,
    customer_type  VARCHAR(10)  NOT NULL CHECK (customer_type IN ('INDIVIDUAL', 'CORPORATE')),
    tax_office     VARCHAR(60),
    tax_number     VARCHAR(11)  UNIQUE,    -- 10 digits for companies, 11 for individuals
    contact_person VARCHAR(100),
    email          VARCHAR(120),
    phone          VARCHAR(20),
    address        VARCHAR(250),
    city           VARCHAR(50),
    created_on     DATE         NOT NULL DEFAULT CURRENT_DATE,
    is_active      BOOLEAN      NOT NULL DEFAULT TRUE
);

CREATE TABLE core.supplier (
    supplier_id        INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    supplier_code      VARCHAR(10)  NOT NULL UNIQUE,
    supplier_name      VARCHAR(150) NOT NULL,
    tax_office         VARCHAR(60),
    tax_number         VARCHAR(11)  UNIQUE,
    contact_person     VARCHAR(100),
    email              VARCHAR(120),
    phone              VARCHAR(20),
    address            VARCHAR(250),
    city               VARCHAR(50),
    payment_terms_days INTEGER      CHECK (payment_terms_days >= 0),
    is_active          BOOLEAN      NOT NULL DEFAULT TRUE
);

CREATE TABLE core.item (
    item_id           INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    item_code         VARCHAR(20)  NOT NULL UNIQUE,
    item_name         VARCHAR(150) NOT NULL,
    description       TEXT,
    category_code     VARCHAR(20)  NOT NULL REFERENCES core.item_category,
    unit_code         VARCHAR(10)  NOT NULL REFERENCES core.unit_of_measure,
    is_purchasable    BOOLEAN      NOT NULL DEFAULT FALSE,
    is_manufacturable BOOLEAN      NOT NULL DEFAULT FALSE,
    is_consumable     BOOLEAN      NOT NULL DEFAULT FALSE,
    is_sellable       BOOLEAN      NOT NULL DEFAULT FALSE,
    is_serialized     BOOLEAN      NOT NULL DEFAULT FALSE,
    standard_cost     NUMERIC(12,2) CHECK (standard_cost >= 0 AND standard_cost <> 'NaN'),
    list_price        NUMERIC(12,2) CHECK (list_price >= 0 AND list_price <> 'NaN'),
    reorder_level     NUMERIC(12,3) CHECK (reorder_level >= 0 AND reorder_level <> 'NaN'),
    lead_time_days    INTEGER       CHECK (lead_time_days >= 0),
    is_active         BOOLEAN      NOT NULL DEFAULT TRUE,
    CONSTRAINT item_has_role CHECK (is_purchasable OR is_manufacturable OR is_consumable OR is_sellable),
    CONSTRAINT sellable_has_price CHECK (NOT is_sellable OR list_price IS NOT NULL)
);

CREATE INDEX ix_item_category ON core.item (category_code);
CREATE INDEX ix_item_unit ON core.item (unit_code);
