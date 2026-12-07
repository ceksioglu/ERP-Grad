-- Order to Cash: orders, shipments, returns, invoices, credit notes and payments. Install after 02-inventory.sql.
CREATE SCHEMA sales;

CREATE TABLE sales.sales_order (
    order_id      INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    order_no      VARCHAR(24) NOT NULL UNIQUE,
    customer_id   INTEGER     NOT NULL REFERENCES core.customer,
    ordered_on    DATE        NOT NULL,
    currency_code VARCHAR(3)  NOT NULL CHECK (currency_code ~ '^[A-Z]{3}$'),
    status        VARCHAR(10) NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT', 'CONFIRMED', 'CANCELLED')),
    created_by    INTEGER     NOT NULL REFERENCES core.employee
);

CREATE INDEX ix_sales_order_customer ON sales.sales_order (customer_id);
CREATE INDEX ix_sales_order_employee ON sales.sales_order (created_by);

-- unit_price excludes tax. The backend keeps the running totals up to date:
-- planned_quantity (production plans), shipped_quantity, returned_quantity and invoiced_quantity.
CREATE TABLE sales.sales_order_line (
    order_line_id     INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    order_id          INTEGER       NOT NULL REFERENCES sales.sales_order,
    line_no           INTEGER       NOT NULL CHECK (line_no > 0),
    item_id           INTEGER       NOT NULL REFERENCES core.item,
    quantity          NUMERIC(12,3) NOT NULL CHECK (quantity > 0 AND quantity <> 'NaN'),
    unit_price        NUMERIC(12,2) NOT NULL CHECK (unit_price >= 0 AND unit_price <> 'NaN'),
    tax_rate          NUMERIC(5,2)  NOT NULL CHECK (tax_rate BETWEEN 0 AND 100),
    planned_quantity  NUMERIC(12,3) NOT NULL DEFAULT 0,
    shipped_quantity  NUMERIC(12,3) NOT NULL DEFAULT 0,
    returned_quantity NUMERIC(12,3) NOT NULL DEFAULT 0,
    invoiced_quantity NUMERIC(12,3) NOT NULL DEFAULT 0,
    UNIQUE (order_id, line_no),
    UNIQUE (order_line_id, item_id),
    UNIQUE (order_line_id, order_id, item_id),
    CONSTRAINT planned_within_ordered CHECK (planned_quantity BETWEEN 0 AND quantity),
    CONSTRAINT shipped_within_ordered CHECK (shipped_quantity BETWEEN 0 AND quantity),
    CONSTRAINT returned_within_shipped CHECK (returned_quantity BETWEEN 0 AND shipped_quantity),
    CONSTRAINT invoiced_within_shipped CHECK (invoiced_quantity BETWEEN 0 AND shipped_quantity)
);

CREATE INDEX ix_sales_order_line_item ON sales.sales_order_line (item_id);

-- One order line shipped from one location, with its SALE_ISSUE movement.
CREATE TABLE sales.shipment (
    shipment_id   INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    order_line_id INTEGER       NOT NULL,
    item_id       INTEGER       NOT NULL,
    location_id   INTEGER       NOT NULL,
    quantity      NUMERIC(12,3) NOT NULL,
    movement_id   INTEGER       NOT NULL UNIQUE,
    movement_type VARCHAR(20)   NOT NULL DEFAULT 'SALE_ISSUE' CHECK (movement_type = 'SALE_ISSUE'),
    UNIQUE (shipment_id, item_id),
    CONSTRAINT shipment_matches_order FOREIGN KEY (order_line_id, item_id)
        REFERENCES sales.sales_order_line (order_line_id, item_id),
    CONSTRAINT shipment_matches_movement FOREIGN KEY (movement_id, movement_type, location_id, item_id, quantity)
        REFERENCES inventory.stock_movement (movement_id, movement_type, location_id, item_id, quantity)
);

CREATE INDEX ix_shipment_order_line ON sales.shipment (order_line_id);

-- The backend keeps paid_amount, credited_amount and refunded_amount up to date.
-- Balance due = total - credited - paid + refunded.
-- A wrong invoice is credited in full and cancelled, so its goods can be invoiced again.
CREATE TABLE sales.customer_invoice (
    invoice_id      INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    invoice_no      VARCHAR(24)   NOT NULL UNIQUE,
    order_id        INTEGER       NOT NULL REFERENCES sales.sales_order,
    issued_on       DATE          NOT NULL,
    due_on          DATE          NOT NULL,
    subtotal_amount NUMERIC(22,2) NOT NULL CHECK (subtotal_amount >= 0 AND subtotal_amount <> 'NaN'),
    tax_amount      NUMERIC(22,2) NOT NULL CHECK (tax_amount >= 0 AND tax_amount <> 'NaN'),
    total_amount    NUMERIC(22,2) GENERATED ALWAYS AS (subtotal_amount + tax_amount) STORED,
    paid_amount     NUMERIC(22,2) NOT NULL DEFAULT 0,
    credited_amount NUMERIC(22,2) NOT NULL DEFAULT 0,
    refunded_amount NUMERIC(22,2) NOT NULL DEFAULT 0,
    status          VARCHAR(10)   NOT NULL DEFAULT 'ISSUED' CHECK (status IN ('ISSUED', 'CANCELLED')),
    issued_by       INTEGER       NOT NULL REFERENCES core.employee,
    UNIQUE (invoice_id, order_id),
    CONSTRAINT due_after_issue CHECK (due_on >= issued_on),
    CONSTRAINT paid_within_total CHECK (paid_amount BETWEEN 0 AND subtotal_amount + tax_amount),
    CONSTRAINT credited_within_total CHECK (credited_amount BETWEEN 0 AND subtotal_amount + tax_amount),
    CONSTRAINT cancelled_invoice_is_credited CHECK (status <> 'CANCELLED' OR credited_amount = subtotal_amount + tax_amount),
    -- Only money the customer no longer owes can be refunded
    CONSTRAINT refunded_within_overpaid CHECK (refunded_amount BETWEEN 0
        AND GREATEST(paid_amount + credited_amount - subtotal_amount - tax_amount, 0))
);

CREATE INDEX ix_customer_invoice_order ON sales.customer_invoice (order_id);
CREATE INDEX ix_customer_invoice_employee ON sales.customer_invoice (issued_by);

-- Shipped goods billed by an invoice.
CREATE TABLE sales.customer_invoice_line (
    invoice_line_id INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    invoice_id      INTEGER       NOT NULL,
    line_no         INTEGER       NOT NULL CHECK (line_no > 0),
    order_id        INTEGER       NOT NULL,
    order_line_id   INTEGER       NOT NULL,
    item_id         INTEGER       NOT NULL,
    quantity        NUMERIC(12,3) NOT NULL CHECK (quantity > 0 AND quantity <> 'NaN'),
    unit_price      NUMERIC(12,2) NOT NULL CHECK (unit_price >= 0 AND unit_price <> 'NaN'),
    tax_rate        NUMERIC(5,2)  NOT NULL CHECK (tax_rate BETWEEN 0 AND 100),
    UNIQUE (invoice_id, line_no),
    CONSTRAINT invoice_line_matches_invoice FOREIGN KEY (invoice_id, order_id)
        REFERENCES sales.customer_invoice (invoice_id, order_id),
    CONSTRAINT invoice_line_matches_order FOREIGN KEY (order_line_id, order_id, item_id)
        REFERENCES sales.sales_order_line (order_line_id, order_id, item_id)
);

CREATE INDEX ix_customer_invoice_line_order ON sales.customer_invoice_line (order_line_id);

-- Reduces what the customer owes on an invoice. A row with reverses_credit_note_id cancels that note.
CREATE TABLE sales.credit_note (
    credit_note_id          INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    credit_note_no          VARCHAR(24)   NOT NULL UNIQUE,
    invoice_id              INTEGER       NOT NULL,
    order_id                INTEGER       NOT NULL,
    issued_on               DATE          NOT NULL,
    reason                  TEXT          NOT NULL,
    subtotal_amount         NUMERIC(22,2) NOT NULL CHECK (subtotal_amount >= 0 AND subtotal_amount <> 'NaN'),
    tax_amount              NUMERIC(22,2) NOT NULL CHECK (tax_amount >= 0 AND tax_amount <> 'NaN'),
    issued_by               INTEGER       NOT NULL REFERENCES core.employee,
    reverses_credit_note_id INTEGER       UNIQUE,
    UNIQUE (credit_note_id, invoice_id, subtotal_amount, tax_amount),
    UNIQUE (credit_note_id, order_id),
    CONSTRAINT credit_note_matches_invoice FOREIGN KEY (invoice_id, order_id)
        REFERENCES sales.customer_invoice (invoice_id, order_id),
    CONSTRAINT reversal_matches_credit_note FOREIGN KEY (reverses_credit_note_id, invoice_id, subtotal_amount, tax_amount)
        REFERENCES sales.credit_note (credit_note_id, invoice_id, subtotal_amount, tax_amount)
);

CREATE INDEX ix_credit_note_invoice ON sales.credit_note (invoice_id);
CREATE INDEX ix_credit_note_employee ON sales.credit_note (issued_by);

-- Goods a customer sent back, with their SALE_RETURN movement and the credit note that covers them.
CREATE TABLE sales.sales_return (
    return_id      INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    credit_note_id INTEGER       NOT NULL,
    order_id       INTEGER       NOT NULL,
    order_line_id  INTEGER       NOT NULL,
    item_id        INTEGER       NOT NULL,
    location_id    INTEGER       NOT NULL,
    quantity       NUMERIC(12,3) NOT NULL,
    movement_id    INTEGER       NOT NULL UNIQUE,
    movement_type  VARCHAR(20)   NOT NULL DEFAULT 'SALE_RETURN' CHECK (movement_type = 'SALE_RETURN'),
    CONSTRAINT return_matches_credit_note FOREIGN KEY (credit_note_id, order_id)
        REFERENCES sales.credit_note (credit_note_id, order_id),
    CONSTRAINT return_matches_order FOREIGN KEY (order_line_id, order_id, item_id)
        REFERENCES sales.sales_order_line (order_line_id, order_id, item_id),
    CONSTRAINT return_matches_movement FOREIGN KEY (movement_id, movement_type, location_id, item_id, quantity)
        REFERENCES inventory.stock_movement (movement_id, movement_type, location_id, item_id, quantity)
);

CREATE INDEX ix_sales_return_credit_note ON sales.sales_return (credit_note_id);
CREATE INDEX ix_sales_return_order_line ON sales.sales_return (order_line_id);

-- Money received (PAYMENT) or given back (REFUND). A row with reverses_payment_id cancels that row.
CREATE TABLE sales.customer_payment (
    payment_id          INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    payment_no          VARCHAR(32)   NOT NULL UNIQUE,
    invoice_id          INTEGER       NOT NULL REFERENCES sales.customer_invoice,
    payment_type        VARCHAR(10)   NOT NULL DEFAULT 'PAYMENT' CHECK (payment_type IN ('PAYMENT', 'REFUND')),
    paid_on             DATE          NOT NULL,
    amount              NUMERIC(22,2) NOT NULL CHECK (amount > 0 AND amount <> 'NaN'),
    recorded_by         INTEGER       NOT NULL REFERENCES core.employee,
    reverses_payment_id INTEGER       UNIQUE,
    UNIQUE (payment_id, invoice_id, payment_type, amount),
    CONSTRAINT reversal_matches_payment FOREIGN KEY (reverses_payment_id, invoice_id, payment_type, amount)
        REFERENCES sales.customer_payment (payment_id, invoice_id, payment_type, amount)
);

CREATE INDEX ix_customer_payment_invoice ON sales.customer_payment (invoice_id);
CREATE INDEX ix_customer_payment_employee ON sales.customer_payment (recorded_by);

CREATE TRIGGER keep_shipment BEFORE UPDATE OR DELETE OR TRUNCATE ON sales.shipment
FOR EACH STATEMENT EXECUTE FUNCTION core.block_change();

-- Only an invoice's running totals and status can change after it is issued.
CREATE TRIGGER keep_customer_invoice
BEFORE UPDATE OF invoice_no, order_id, issued_on, due_on, subtotal_amount, tax_amount, issued_by
    OR DELETE OR TRUNCATE ON sales.customer_invoice
FOR EACH STATEMENT EXECUTE FUNCTION core.block_change();

CREATE TRIGGER keep_customer_invoice_line BEFORE UPDATE OR DELETE OR TRUNCATE ON sales.customer_invoice_line
FOR EACH STATEMENT EXECUTE FUNCTION core.block_change();

CREATE TRIGGER keep_credit_note BEFORE UPDATE OR DELETE OR TRUNCATE ON sales.credit_note
FOR EACH STATEMENT EXECUTE FUNCTION core.block_change();

CREATE TRIGGER keep_sales_return BEFORE UPDATE OR DELETE OR TRUNCATE ON sales.sales_return
FOR EACH STATEMENT EXECUTE FUNCTION core.block_change();

CREATE TRIGGER keep_customer_payment BEFORE UPDATE OR DELETE OR TRUNCATE ON sales.customer_payment
FOR EACH STATEMENT EXECUTE FUNCTION core.block_change();
