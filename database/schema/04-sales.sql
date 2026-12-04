-- Order to Cash: orders, shipments, invoices and payments. Install after 02-inventory.sql.
SET client_encoding = 'UTF8';

BEGIN;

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

-- unit_price excludes tax. The backend adds to shipped_quantity with each shipment.
CREATE TABLE sales.sales_order_line (
    order_line_id    INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    order_id         INTEGER       NOT NULL REFERENCES sales.sales_order,
    line_no          INTEGER       NOT NULL CHECK (line_no > 0),
    item_id          INTEGER       NOT NULL REFERENCES core.item,
    quantity         NUMERIC(12,3) NOT NULL CHECK (quantity > 0 AND quantity <> 'NaN'),
    unit_price       NUMERIC(12,2) NOT NULL CHECK (unit_price >= 0 AND unit_price <> 'NaN'),
    tax_rate         NUMERIC(5,2)  NOT NULL CHECK (tax_rate BETWEEN 0 AND 100),
    shipped_quantity NUMERIC(12,3) NOT NULL DEFAULT 0,
    UNIQUE (order_id, line_no),
    UNIQUE (order_line_id, item_id),
    CONSTRAINT shipped_within_ordered CHECK (shipped_quantity BETWEEN 0 AND quantity)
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
    CONSTRAINT shipment_matches_order FOREIGN KEY (order_line_id, item_id)
        REFERENCES sales.sales_order_line (order_line_id, item_id),
    CONSTRAINT shipment_matches_movement FOREIGN KEY (movement_id, location_id, item_id, quantity)
        REFERENCES inventory.stock_movement (movement_id, location_id, item_id, quantity)
);

CREATE INDEX ix_shipment_order_line ON sales.shipment (order_line_id);

-- The backend adds to paid_amount with each payment.
CREATE TABLE sales.customer_invoice (
    invoice_id      INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    invoice_no      VARCHAR(24)   NOT NULL UNIQUE,
    order_id        INTEGER       NOT NULL UNIQUE REFERENCES sales.sales_order,
    issued_on       DATE          NOT NULL,
    due_on          DATE          NOT NULL,
    subtotal_amount NUMERIC(22,2) NOT NULL CHECK (subtotal_amount >= 0 AND subtotal_amount <> 'NaN'),
    tax_amount      NUMERIC(22,2) NOT NULL CHECK (tax_amount >= 0 AND tax_amount <> 'NaN'),
    total_amount    NUMERIC(22,2) GENERATED ALWAYS AS (subtotal_amount + tax_amount) STORED,
    paid_amount     NUMERIC(22,2) NOT NULL DEFAULT 0,
    issued_by       INTEGER       NOT NULL REFERENCES core.employee,
    CONSTRAINT due_after_issue CHECK (due_on >= issued_on),
    CONSTRAINT paid_within_total CHECK (paid_amount BETWEEN 0 AND subtotal_amount + tax_amount)
);

CREATE INDEX ix_customer_invoice_employee ON sales.customer_invoice (issued_by);

-- A row with reverses_payment_id cancels that payment, so it lowers paid_amount.
CREATE TABLE sales.customer_payment (
    payment_id          INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    payment_no          VARCHAR(32)   NOT NULL UNIQUE,
    invoice_id          INTEGER       NOT NULL REFERENCES sales.customer_invoice,
    received_on         DATE          NOT NULL,
    amount              NUMERIC(22,2) NOT NULL CHECK (amount > 0 AND amount <> 'NaN'),
    recorded_by         INTEGER       NOT NULL REFERENCES core.employee,
    reverses_payment_id INTEGER       UNIQUE,
    UNIQUE (payment_id, invoice_id, amount),
    CONSTRAINT reversal_matches_payment FOREIGN KEY (reverses_payment_id, invoice_id, amount)
        REFERENCES sales.customer_payment (payment_id, invoice_id, amount)
);

CREATE INDEX ix_customer_payment_invoice ON sales.customer_payment (invoice_id);
CREATE INDEX ix_customer_payment_employee ON sales.customer_payment (recorded_by);

CREATE TRIGGER keep_shipment BEFORE UPDATE OR DELETE OR TRUNCATE ON sales.shipment
FOR EACH STATEMENT EXECUTE FUNCTION core.block_change();

CREATE TRIGGER keep_customer_payment BEFORE UPDATE OR DELETE OR TRUNCATE ON sales.customer_payment
FOR EACH STATEMENT EXECUTE FUNCTION core.block_change();

COMMIT;
