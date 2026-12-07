-- Stock locations, the shared stock ledger and current balances. Install after 01-core.sql.
CREATE SCHEMA inventory;

CREATE TABLE inventory.stock_location (
    location_id   INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    location_code VARCHAR(24)  NOT NULL UNIQUE,
    location_name VARCHAR(100) NOT NULL,
    location_type VARCHAR(12)  NOT NULL CHECK (location_type IN ('STORE', 'WAREHOUSE'))
);

-- direction: 1 adds stock, -1 removes it
CREATE TABLE inventory.movement_type (
    movement_type VARCHAR(20) PRIMARY KEY,
    type_name     VARCHAR(60) NOT NULL,
    direction     SMALLINT    NOT NULL CHECK (direction IN (1, -1)),
    UNIQUE (movement_type, direction)
);

INSERT INTO inventory.movement_type (movement_type, type_name, direction) VALUES
    ('RECEIPT',         'Satın alma girişi',      1),
    ('PURCHASE_RETURN', 'Tedarikçiye iade',      -1),
    ('SALE_ISSUE',      'Satış çıkışı',          -1),
    ('SALE_RETURN',     'Müşteri iadesi',         1),
    ('PROD_ISSUE',      'Üretime malzeme çıkışı', -1),
    ('PROD_RETURN',     'Üretimden malzeme iadesi', 1),
    ('PROD_RECEIPT',    'Üretimden giriş',        1),
    ('TRANSFER_OUT',    'Transfer çıkışı',       -1),
    ('TRANSFER_IN',     'Transfer girişi',        1),
    ('ADJUSTMENT_OUT',  'Sayım eksiği',          -1),
    ('ADJUSTMENT_IN',   'Sayım fazlası',          1),
    ('REVERSAL_OUT',    'Giriş iptali',          -1),
    ('REVERSAL_IN',     'Çıkış iptali',           1);

-- Documents in other modules reference (movement_id, movement_type, location_id, item_id, quantity),
-- so a document and its movement always agree, and each document gets only its own movement type.
-- direction copies movement_type.direction, so a reversal can point at the original's direction.
-- It is empty for reversals, which can't be reversed themselves.
CREATE TABLE inventory.stock_movement (
    movement_id          INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    movement_type        VARCHAR(20)   NOT NULL REFERENCES inventory.movement_type,
    location_id          INTEGER       NOT NULL REFERENCES inventory.stock_location,
    item_id              INTEGER       NOT NULL REFERENCES core.item,
    quantity             NUMERIC(12,3) NOT NULL CHECK (quantity > 0 AND quantity <> 'NaN'),
    moved_on             DATE          NOT NULL,
    recorded_by          INTEGER       NOT NULL REFERENCES core.employee,
    recorded_at          TIMESTAMPTZ   NOT NULL DEFAULT now(),
    reason               TEXT,
    reverses_movement_id INTEGER       UNIQUE,
    direction            SMALLINT GENERATED ALWAYS AS (CASE
        WHEN movement_type IN ('RECEIPT', 'SALE_RETURN', 'PROD_RETURN', 'PROD_RECEIPT', 'TRANSFER_IN', 'ADJUSTMENT_IN') THEN 1
        WHEN movement_type IN ('PURCHASE_RETURN', 'SALE_ISSUE', 'PROD_ISSUE', 'TRANSFER_OUT', 'ADJUSTMENT_OUT') THEN -1
    END) STORED,
    -- REVERSAL_OUT takes back stock that came in, REVERSAL_IN puts back stock that went out
    reverses_direction   SMALLINT GENERATED ALWAYS AS (CASE movement_type
        WHEN 'REVERSAL_OUT' THEN 1
        WHEN 'REVERSAL_IN' THEN -1
    END) STORED,
    UNIQUE (movement_id, movement_type, location_id, item_id, quantity),
    UNIQUE (movement_id, location_id, item_id, quantity, direction),
    -- A new movement type must be added to the direction list above
    CONSTRAINT direction_matches_type FOREIGN KEY (movement_type, direction)
        REFERENCES inventory.movement_type (movement_type, direction),
    CONSTRAINT movement_type_has_direction
        CHECK (direction IS NOT NULL OR movement_type IN ('REVERSAL_IN', 'REVERSAL_OUT')),
    CONSTRAINT reversal_matches_original
        FOREIGN KEY (reverses_movement_id, location_id, item_id, quantity, reverses_direction)
        REFERENCES inventory.stock_movement (movement_id, location_id, item_id, quantity, direction),
    CONSTRAINT reversal_has_original
        CHECK ((movement_type IN ('REVERSAL_IN', 'REVERSAL_OUT')) = (reverses_movement_id IS NOT NULL)),
    CONSTRAINT correction_has_reason
        CHECK (movement_type NOT IN ('ADJUSTMENT_IN', 'ADJUSTMENT_OUT', 'REVERSAL_IN', 'REVERSAL_OUT') OR reason IS NOT NULL)
);

CREATE INDEX ix_stock_movement_stock ON inventory.stock_movement (location_id, item_id, moved_on);
CREATE INDEX ix_stock_movement_item ON inventory.stock_movement (item_id);
CREATE INDEX ix_stock_movement_type ON inventory.stock_movement (movement_type);
CREATE INDEX ix_stock_movement_employee ON inventory.stock_movement (recorded_by);

-- Kept up to date by the trigger below. Read only for everyone else.
CREATE TABLE inventory.stock_balance (
    location_id      INTEGER       NOT NULL REFERENCES inventory.stock_location,
    item_id          INTEGER       NOT NULL REFERENCES core.item,
    quantity_on_hand NUMERIC(15,3) NOT NULL,
    PRIMARY KEY (location_id, item_id),
    CONSTRAINT stock_not_negative CHECK (quantity_on_hand >= 0)
);

CREATE INDEX ix_stock_balance_item ON inventory.stock_balance (item_id);

-- Moves stock between two locations: one TRANSFER_OUT and one TRANSFER_IN movement.
CREATE TABLE inventory.stock_transfer (
    transfer_id      INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    item_id          INTEGER       NOT NULL,
    quantity         NUMERIC(12,3) NOT NULL,
    from_location_id INTEGER       NOT NULL,
    to_location_id   INTEGER       NOT NULL,
    out_movement_id  INTEGER       NOT NULL UNIQUE,
    out_type         VARCHAR(20)   NOT NULL DEFAULT 'TRANSFER_OUT' CHECK (out_type = 'TRANSFER_OUT'),
    in_movement_id   INTEGER       NOT NULL UNIQUE,
    in_type          VARCHAR(20)   NOT NULL DEFAULT 'TRANSFER_IN' CHECK (in_type = 'TRANSFER_IN'),
    CONSTRAINT transfer_changes_location CHECK (from_location_id <> to_location_id),
    CONSTRAINT transfer_matches_out FOREIGN KEY (out_movement_id, out_type, from_location_id, item_id, quantity)
        REFERENCES inventory.stock_movement (movement_id, movement_type, location_id, item_id, quantity),
    CONSTRAINT transfer_matches_in FOREIGN KEY (in_movement_id, in_type, to_location_id, item_id, quantity)
        REFERENCES inventory.stock_movement (movement_id, movement_type, location_id, item_id, quantity)
);

CREATE FUNCTION inventory.update_stock_balance() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    INSERT INTO inventory.stock_balance (location_id, item_id, quantity_on_hand)
    VALUES (NEW.location_id, NEW.item_id, 0)
    ON CONFLICT (location_id, item_id) DO NOTHING;

    UPDATE inventory.stock_balance
    SET quantity_on_hand = quantity_on_hand + NEW.quantity *
        (SELECT direction FROM inventory.movement_type WHERE movement_type = NEW.movement_type)
    WHERE location_id = NEW.location_id AND item_id = NEW.item_id;
    RETURN NULL;
END;
$$;

CREATE TRIGGER update_stock_balance AFTER INSERT ON inventory.stock_movement
FOR EACH ROW EXECUTE FUNCTION inventory.update_stock_balance();

CREATE TRIGGER keep_stock_movement BEFORE UPDATE OR DELETE OR TRUNCATE ON inventory.stock_movement
FOR EACH STATEMENT EXECUTE FUNCTION core.block_change();

CREATE TRIGGER keep_stock_transfer BEFORE UPDATE OR DELETE OR TRUNCATE ON inventory.stock_transfer
FOR EACH STATEMENT EXECUTE FUNCTION core.block_change();

-- A trigger depth of 0 means someone is editing the balance directly.
CREATE TRIGGER keep_stock_balance BEFORE INSERT OR UPDATE OR DELETE OR TRUNCATE ON inventory.stock_balance
FOR EACH STATEMENT WHEN (pg_trigger_depth() = 0) EXECUTE FUNCTION core.block_change();

-- Changing a direction would make existing balances wrong.
CREATE TRIGGER keep_movement_direction BEFORE UPDATE OF direction ON inventory.movement_type
FOR EACH STATEMENT EXECUTE FUNCTION core.block_change();
