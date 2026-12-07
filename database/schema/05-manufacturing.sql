-- Plan to Manufacture: recipes, production plans and production orders. Install after 04-sales.sql.
CREATE SCHEMA engineering;
CREATE SCHEMA planning;
CREATE SCHEMA production;

-- Engineering ---------------------------------------------------------------------------

-- Bill of materials: one revision of an item's recipe. Line quantities make base_quantity units.
CREATE TABLE engineering.bom (
    bom_id         INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    item_id        INTEGER       NOT NULL REFERENCES core.item,
    revision       VARCHAR(10)   NOT NULL,
    status         VARCHAR(10)   NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT', 'APPROVED', 'OBSOLETE')),
    base_quantity  NUMERIC(12,3) NOT NULL DEFAULT 1 CHECK (base_quantity > 0 AND base_quantity <> 'NaN'),
    effective_from DATE          NOT NULL,
    effective_to   DATE,
    approved_by    INTEGER       REFERENCES core.employee,
    UNIQUE (item_id, revision),
    UNIQUE (bom_id, item_id),
    CONSTRAINT bom_dates CHECK (effective_to >= effective_from),
    CONSTRAINT approved_bom_has_approver CHECK (status <> 'APPROVED' OR approved_by IS NOT NULL),
    CONSTRAINT approved_bom_no_overlap
        EXCLUDE USING gist (item_id WITH =, daterange(effective_from, effective_to, '[]') WITH &&) WHERE (status = 'APPROVED')
);

CREATE INDEX ix_bom_approver ON engineering.bom (approved_by);

CREATE TABLE engineering.bom_line (
    bom_line_id       INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    bom_id            INTEGER       NOT NULL REFERENCES engineering.bom ON DELETE CASCADE,
    line_no           INTEGER       NOT NULL CHECK (line_no > 0),
    component_item_id INTEGER       NOT NULL REFERENCES core.item,
    quantity_per      NUMERIC(14,4) NOT NULL CHECK (quantity_per > 0 AND quantity_per <> 'NaN'),
    scrap_percent     NUMERIC(5,2)  NOT NULL DEFAULT 0 CHECK (scrap_percent >= 0 AND scrap_percent < 100),
    UNIQUE (bom_id, line_no),
    UNIQUE (bom_id, component_item_id)
);

CREATE INDEX ix_bom_line_component ON engineering.bom_line (component_item_id);

CREATE TABLE engineering.work_center (
    work_center_id         INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    work_center_code       VARCHAR(15)   NOT NULL UNIQUE,
    work_center_name       VARCHAR(100)  NOT NULL,
    department_id          INTEGER       NOT NULL REFERENCES core.department,
    capacity_hours_per_day NUMERIC(5,2)  NOT NULL CHECK (capacity_hours_per_day > 0 AND capacity_hours_per_day <= 24),
    hourly_rate            NUMERIC(10,2) CHECK (hourly_rate >= 0 AND hourly_rate <> 'NaN'),
    is_active              BOOLEAN       NOT NULL DEFAULT TRUE
);

CREATE INDEX ix_work_center_department ON engineering.work_center (department_id);

-- Routing: the steps that make an item.
CREATE TABLE engineering.routing (
    routing_id INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    item_id    INTEGER     NOT NULL REFERENCES core.item,
    revision   VARCHAR(10) NOT NULL,
    status     VARCHAR(10) NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT', 'APPROVED', 'OBSOLETE')),
    UNIQUE (item_id, revision),
    UNIQUE (routing_id, item_id)
);

CREATE TABLE engineering.routing_operation (
    routing_operation_id INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    routing_id           INTEGER      NOT NULL REFERENCES engineering.routing ON DELETE CASCADE,
    operation_no         INTEGER      NOT NULL CHECK (operation_no > 0),
    operation_name       VARCHAR(100) NOT NULL,
    work_center_id       INTEGER      NOT NULL REFERENCES engineering.work_center,
    setup_minutes        NUMERIC(8,2) NOT NULL DEFAULT 0 CHECK (setup_minutes >= 0 AND setup_minutes <> 'NaN'),
    run_minutes_per_unit NUMERIC(8,2) NOT NULL CHECK (run_minutes_per_unit >= 0 AND run_minutes_per_unit <> 'NaN'),
    UNIQUE (routing_id, operation_no),
    UNIQUE (routing_operation_id, routing_id)
);

CREATE INDEX ix_routing_operation_work_center ON engineering.routing_operation (work_center_id);

-- Planning ------------------------------------------------------------------------------

CREATE TABLE planning.production_plan (
    production_plan_id INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    plan_no            VARCHAR(20)  NOT NULL UNIQUE,
    plan_name          VARCHAR(150) NOT NULL,
    period_start       DATE         NOT NULL,
    period_end         DATE         NOT NULL,
    status             VARCHAR(10)  NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT', 'APPROVED', 'CLOSED')),
    created_by         INTEGER      NOT NULL REFERENCES core.employee,
    approved_by        INTEGER      REFERENCES core.employee,
    created_at         TIMESTAMPTZ  NOT NULL DEFAULT now(),
    CONSTRAINT plan_period CHECK (period_end >= period_start),
    CONSTRAINT approved_plan_has_approver CHECK (status = 'DRAFT' OR approved_by IS NOT NULL)
);

CREATE INDEX ix_production_plan_creator ON planning.production_plan (created_by);
CREATE INDEX ix_production_plan_approver ON planning.production_plan (approved_by);

-- sales_order_line_id is empty for stock and for parts other lines need.
-- The backend adds to assigned_quantity with each production order.
CREATE TABLE planning.production_plan_line (
    production_plan_line_id INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    production_plan_id      INTEGER       NOT NULL REFERENCES planning.production_plan ON DELETE CASCADE,
    line_no                 INTEGER       NOT NULL CHECK (line_no > 0),
    item_id                 INTEGER       NOT NULL REFERENCES core.item,
    sales_order_line_id     INTEGER,
    planned_quantity        NUMERIC(12,3) NOT NULL CHECK (planned_quantity > 0 AND planned_quantity <> 'NaN'),
    assigned_quantity       NUMERIC(12,3) NOT NULL DEFAULT 0,
    planned_start_date      DATE          NOT NULL,
    planned_finish_date     DATE          NOT NULL,
    UNIQUE (production_plan_id, line_no),
    UNIQUE (production_plan_line_id, item_id),
    CONSTRAINT plan_line_matches_sale FOREIGN KEY (sales_order_line_id, item_id)
        REFERENCES sales.sales_order_line (order_line_id, item_id),
    CONSTRAINT plan_line_dates CHECK (planned_finish_date >= planned_start_date),
    CONSTRAINT assigned_within_planned CHECK (assigned_quantity BETWEEN 0 AND planned_quantity)
);

CREATE INDEX ix_plan_line_item ON planning.production_plan_line (item_id);
CREATE INDEX ix_plan_line_sale ON planning.production_plan_line (sales_order_line_id);

CREATE TABLE planning.material_requirement (
    material_requirement_id INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    production_plan_line_id INTEGER       NOT NULL REFERENCES planning.production_plan_line ON DELETE CASCADE,
    component_item_id       INTEGER       NOT NULL REFERENCES core.item,
    gross_requirement       NUMERIC(14,4) NOT NULL CHECK (gross_requirement >= 0 AND gross_requirement <> 'NaN'),
    needed_by_date          DATE          NOT NULL,
    UNIQUE (production_plan_line_id, component_item_id)
);

CREATE INDEX ix_material_requirement_component ON planning.material_requirement (component_item_id);

-- Stock on hand when the plan was calculated, saved once per item so it isn't subtracted twice.
CREATE TABLE planning.plan_stock_snapshot (
    production_plan_id INTEGER       NOT NULL REFERENCES planning.production_plan ON DELETE CASCADE,
    item_id            INTEGER       NOT NULL REFERENCES core.item,
    on_hand_quantity   NUMERIC(15,3) NOT NULL CHECK (on_hand_quantity >= 0 AND on_hand_quantity <> 'NaN'),
    PRIMARY KEY (production_plan_id, item_id)
);

CREATE INDEX ix_plan_stock_snapshot_item ON planning.plan_stock_snapshot (item_id);

-- Production ----------------------------------------------------------------------------

-- The plan line, BOM and routing must all be for the item being made.
-- The backend adds to received_quantity with each production receipt.
CREATE TABLE production.production_order (
    production_order_id     INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    order_no                VARCHAR(20)   NOT NULL UNIQUE,
    production_plan_line_id INTEGER       NOT NULL,
    item_id                 INTEGER       NOT NULL REFERENCES core.item,
    bom_id                  INTEGER       NOT NULL,
    routing_id              INTEGER       NOT NULL,
    planned_quantity        NUMERIC(12,3) NOT NULL CHECK (planned_quantity > 0 AND planned_quantity <> 'NaN'),
    received_quantity       NUMERIC(12,3) NOT NULL DEFAULT 0,
    status                  VARCHAR(12)   NOT NULL DEFAULT 'PLANNED'
                            CHECK (status IN ('PLANNED', 'RELEASED', 'IN_PROGRESS', 'COMPLETED', 'CANCELLED')),
    planned_start_date      DATE          NOT NULL,
    planned_finish_date     DATE          NOT NULL,
    actual_start_date       DATE,
    actual_finish_date      DATE,
    responsible_employee_id INTEGER       NOT NULL REFERENCES core.employee,
    UNIQUE (production_order_id, item_id),
    UNIQUE (production_order_id, bom_id),
    UNIQUE (production_order_id, routing_id),
    CONSTRAINT order_matches_plan_line FOREIGN KEY (production_plan_line_id, item_id)
        REFERENCES planning.production_plan_line (production_plan_line_id, item_id),
    CONSTRAINT order_matches_bom FOREIGN KEY (bom_id, item_id) REFERENCES engineering.bom (bom_id, item_id),
    CONSTRAINT order_matches_routing FOREIGN KEY (routing_id, item_id) REFERENCES engineering.routing (routing_id, item_id),
    CONSTRAINT order_planned_dates CHECK (planned_finish_date >= planned_start_date),
    CONSTRAINT order_actual_dates CHECK (actual_finish_date IS NULL
        OR (actual_start_date IS NOT NULL AND actual_finish_date >= actual_start_date)),
    CONSTRAINT started_order_has_start CHECK (status NOT IN ('IN_PROGRESS', 'COMPLETED') OR actual_start_date IS NOT NULL),
    CONSTRAINT completed_order_has_finish CHECK (status <> 'COMPLETED' OR actual_finish_date IS NOT NULL),
    CONSTRAINT received_within_planned CHECK (received_quantity BETWEEN 0 AND planned_quantity)
);

CREATE INDEX ix_production_order_plan_line ON production.production_order (production_plan_line_id);
CREATE INDEX ix_production_order_item ON production.production_order (item_id);
CREATE INDEX ix_production_order_bom ON production.production_order (bom_id);
CREATE INDEX ix_production_order_routing ON production.production_order (routing_id);
CREATE INDEX ix_production_order_employee ON production.production_order (responsible_employee_id);

-- Materials the order needs, copied from its own BOM.
-- The backend adds to issued_quantity with each issue and subtracts with each return.
CREATE TABLE production.production_order_component (
    production_order_component_id INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    production_order_id           INTEGER       NOT NULL,
    bom_id                        INTEGER       NOT NULL,
    component_item_id             INTEGER       NOT NULL,
    required_quantity             NUMERIC(12,3) NOT NULL CHECK (required_quantity > 0 AND required_quantity <> 'NaN'),
    issued_quantity               NUMERIC(12,3) NOT NULL DEFAULT 0,
    UNIQUE (production_order_id, component_item_id),
    CONSTRAINT component_matches_order FOREIGN KEY (production_order_id, bom_id)
        REFERENCES production.production_order (production_order_id, bom_id) ON DELETE CASCADE,
    CONSTRAINT component_matches_bom FOREIGN KEY (bom_id, component_item_id)
        REFERENCES engineering.bom_line (bom_id, component_item_id),
    CONSTRAINT issued_within_required CHECK (issued_quantity BETWEEN 0 AND required_quantity)
);

CREATE INDEX ix_order_component_bom_line ON production.production_order_component (bom_id, component_item_id);

-- Steps of the order, copied from its own routing.
CREATE TABLE production.production_order_operation (
    production_order_operation_id INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    production_order_id           INTEGER       NOT NULL,
    routing_id                    INTEGER       NOT NULL,
    routing_operation_id          INTEGER       NOT NULL,
    planned_setup_minutes         NUMERIC(10,2) NOT NULL CHECK (planned_setup_minutes >= 0 AND planned_setup_minutes <> 'NaN'),
    planned_run_minutes           NUMERIC(10,2) NOT NULL CHECK (planned_run_minutes >= 0 AND planned_run_minutes <> 'NaN'),
    status                        VARCHAR(12)   NOT NULL DEFAULT 'WAITING' CHECK (status IN ('WAITING', 'IN_PROGRESS', 'COMPLETED')),
    operator_id                   INTEGER       REFERENCES core.employee,
    UNIQUE (production_order_id, routing_operation_id),
    CONSTRAINT operation_matches_order FOREIGN KEY (production_order_id, routing_id)
        REFERENCES production.production_order (production_order_id, routing_id) ON DELETE CASCADE,
    CONSTRAINT operation_matches_routing FOREIGN KEY (routing_operation_id, routing_id)
        REFERENCES engineering.routing_operation (routing_operation_id, routing_id)
);

CREATE INDEX ix_order_operation_routing ON production.production_order_operation (routing_operation_id);
CREATE INDEX ix_order_operation_operator ON production.production_order_operation (operator_id);

-- Material issued to an order (PROD_ISSUE movement) or returned from it (PROD_RETURN movement).
-- A return must set movement_type to PROD_RETURN.
CREATE TABLE production.material_movement (
    material_movement_id INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    production_order_id  INTEGER       NOT NULL,
    component_item_id    INTEGER       NOT NULL,
    location_id          INTEGER       NOT NULL,
    quantity             NUMERIC(12,3) NOT NULL,
    movement_id          INTEGER       NOT NULL UNIQUE,
    movement_type        VARCHAR(20)   NOT NULL DEFAULT 'PROD_ISSUE' CHECK (movement_type IN ('PROD_ISSUE', 'PROD_RETURN')),
    CONSTRAINT material_matches_order FOREIGN KEY (production_order_id, component_item_id)
        REFERENCES production.production_order_component (production_order_id, component_item_id),
    CONSTRAINT material_matches_movement FOREIGN KEY (movement_id, movement_type, location_id, component_item_id, quantity)
        REFERENCES inventory.stock_movement (movement_id, movement_type, location_id, item_id, quantity)
);

CREATE INDEX ix_material_movement_order ON production.material_movement (production_order_id, component_item_id);

-- Finished goods received from an order, with their PROD_RECEIPT movement.
CREATE TABLE production.production_receipt (
    production_receipt_id INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    production_order_id   INTEGER       NOT NULL,
    item_id               INTEGER       NOT NULL,
    location_id           INTEGER       NOT NULL,
    quantity              NUMERIC(12,3) NOT NULL,
    movement_id           INTEGER       NOT NULL UNIQUE,
    movement_type         VARCHAR(20)   NOT NULL DEFAULT 'PROD_RECEIPT' CHECK (movement_type = 'PROD_RECEIPT'),
    inspected_by          INTEGER       REFERENCES core.employee,
    notes                 TEXT,
    CONSTRAINT receipt_matches_order FOREIGN KEY (production_order_id, item_id)
        REFERENCES production.production_order (production_order_id, item_id),
    CONSTRAINT receipt_matches_movement FOREIGN KEY (movement_id, movement_type, location_id, item_id, quantity)
        REFERENCES inventory.stock_movement (movement_id, movement_type, location_id, item_id, quantity)
);

CREATE INDEX ix_production_receipt_order ON production.production_receipt (production_order_id);
CREATE INDEX ix_production_receipt_inspector ON production.production_receipt (inspected_by);

-- One row per physical unit of a serialized item.
CREATE TABLE production.item_unit (
    item_unit_id        INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    item_id             INTEGER     NOT NULL,
    production_order_id INTEGER     NOT NULL,
    serial_number       VARCHAR(40) NOT NULL,
    status              VARCHAR(10) NOT NULL DEFAULT 'IN_STOCK' CHECK (status IN ('IN_STOCK', 'SHIPPED', 'SCRAPPED')),
    shipment_id         INTEGER,
    UNIQUE (item_id, serial_number),
    CONSTRAINT unit_matches_order FOREIGN KEY (production_order_id, item_id)
        REFERENCES production.production_order (production_order_id, item_id),
    CONSTRAINT unit_matches_shipment FOREIGN KEY (shipment_id, item_id) REFERENCES sales.shipment (shipment_id, item_id),
    CONSTRAINT shipped_unit_has_shipment CHECK ((status = 'SHIPPED') = (shipment_id IS NOT NULL))
);

CREATE INDEX ix_item_unit_order ON production.item_unit (production_order_id);
CREATE INDEX ix_item_unit_shipment ON production.item_unit (shipment_id);

CREATE TRIGGER keep_material_movement BEFORE UPDATE OR DELETE OR TRUNCATE ON production.material_movement
FOR EACH STATEMENT EXECUTE FUNCTION core.block_change();

CREATE TRIGGER keep_production_receipt BEFORE UPDATE OR DELETE OR TRUNCATE ON production.production_receipt
FOR EACH STATEMENT EXECUTE FUNCTION core.block_change();
