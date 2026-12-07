-- Purchase to Pay: requisitions, orders, goods receipts, invoices and payments. Install after 05-manufacturing.sql.
CREATE SCHEMA purchasing;

-- Which suppliers sell which items, and at what price.
CREATE TABLE purchasing.item_supplier (
    item_id            INTEGER       NOT NULL REFERENCES core.item,
    supplier_id        INTEGER       NOT NULL REFERENCES core.supplier,
    supplier_item_code VARCHAR(40),
    unit_price         NUMERIC(12,2) NOT NULL CHECK (unit_price >= 0 AND unit_price <> 'NaN'),
    currency_code      VARCHAR(3)    NOT NULL CHECK (currency_code ~ '^[A-Z]{3}$'),
    lead_time_days     INTEGER       CHECK (lead_time_days >= 0),
    min_order_quantity NUMERIC(12,3) CHECK (min_order_quantity > 0 AND min_order_quantity <> 'NaN'),
    is_preferred       BOOLEAN       NOT NULL DEFAULT FALSE,
    PRIMARY KEY (item_id, supplier_id)
);

CREATE UNIQUE INDEX one_preferred_supplier ON purchasing.item_supplier (item_id) WHERE is_preferred;
CREATE INDEX ix_item_supplier_supplier ON purchasing.item_supplier (supplier_id);

-- production_plan_id is set when the request covers a plan's material shortage.
CREATE TABLE purchasing.purchase_requisition (
    requisition_id     INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    requisition_no     VARCHAR(24) NOT NULL UNIQUE,
    department_id      INTEGER     NOT NULL REFERENCES core.department,
    production_plan_id INTEGER     REFERENCES planning.production_plan,
    requested_by       INTEGER     NOT NULL REFERENCES core.employee,
    requested_on       DATE        NOT NULL,
    required_by        DATE        NOT NULL,
    priority           VARCHAR(10) NOT NULL DEFAULT 'MEDIUM' CHECK (priority IN ('LOW', 'MEDIUM', 'HIGH', 'URGENT')),
    status             VARCHAR(10) NOT NULL DEFAULT 'DRAFT'
                       CHECK (status IN ('DRAFT', 'SUBMITTED', 'APPROVED', 'REJECTED', 'CLOSED', 'CANCELLED')),
    approved_by        INTEGER     REFERENCES core.employee,
    notes              TEXT,
    CONSTRAINT requisition_dates CHECK (required_by >= requested_on),
    CONSTRAINT approved_requisition_has_approver CHECK (status NOT IN ('APPROVED', 'CLOSED') OR approved_by IS NOT NULL)
);

CREATE INDEX ix_requisition_department ON purchasing.purchase_requisition (department_id);
CREATE INDEX ix_requisition_plan ON purchasing.purchase_requisition (production_plan_id);
CREATE INDEX ix_requisition_requester ON purchasing.purchase_requisition (requested_by);
CREATE INDEX ix_requisition_approver ON purchasing.purchase_requisition (approved_by);

CREATE TABLE purchasing.purchase_requisition_line (
    requisition_line_id INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    requisition_id      INTEGER       NOT NULL REFERENCES purchasing.purchase_requisition ON DELETE CASCADE,
    line_no             INTEGER       NOT NULL CHECK (line_no > 0),
    item_id             INTEGER       NOT NULL REFERENCES core.item,
    quantity            NUMERIC(12,3) NOT NULL CHECK (quantity > 0 AND quantity <> 'NaN'),
    estimated_unit_cost NUMERIC(12,2) CHECK (estimated_unit_cost >= 0 AND estimated_unit_cost <> 'NaN'),
    UNIQUE (requisition_id, line_no),
    UNIQUE (requisition_line_id, item_id)
);

CREATE INDEX ix_requisition_line_item ON purchasing.purchase_requisition_line (item_id);

CREATE TABLE purchasing.purchase_order (
    order_id           INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    order_no           VARCHAR(24) NOT NULL UNIQUE,
    supplier_id        INTEGER     NOT NULL REFERENCES core.supplier,
    ordered_on         DATE        NOT NULL,
    expected_on        DATE        NOT NULL,
    payment_terms_days INTEGER     NOT NULL CHECK (payment_terms_days >= 0),
    currency_code      VARCHAR(3)  NOT NULL CHECK (currency_code ~ '^[A-Z]{3}$'),
    status             VARCHAR(10) NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT', 'APPROVED', 'SENT', 'CLOSED', 'CANCELLED')),
    created_by         INTEGER     NOT NULL REFERENCES core.employee,
    approved_by        INTEGER     REFERENCES core.employee,
    shipping_address   TEXT,
    notes              TEXT,
    UNIQUE (order_id, supplier_id, currency_code),
    CONSTRAINT purchase_order_dates CHECK (expected_on >= ordered_on),
    CONSTRAINT approved_order_has_approver CHECK (status IN ('DRAFT', 'CANCELLED') OR approved_by IS NOT NULL)
);

CREATE INDEX ix_purchase_order_supplier ON purchasing.purchase_order (supplier_id);
CREATE INDEX ix_purchase_order_creator ON purchasing.purchase_order (created_by);
CREATE INDEX ix_purchase_order_approver ON purchasing.purchase_order (approved_by);

-- unit_price excludes tax. The backend adds accepted goods to received_quantity.
CREATE TABLE purchasing.purchase_order_line (
    order_line_id       INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    order_id            INTEGER       NOT NULL REFERENCES purchasing.purchase_order,
    line_no             INTEGER       NOT NULL CHECK (line_no > 0),
    requisition_line_id INTEGER,
    item_id             INTEGER       NOT NULL REFERENCES core.item,
    quantity            NUMERIC(12,3) NOT NULL CHECK (quantity > 0 AND quantity <> 'NaN'),
    unit_price          NUMERIC(12,2) NOT NULL CHECK (unit_price >= 0 AND unit_price <> 'NaN'),
    received_quantity   NUMERIC(12,3) NOT NULL DEFAULT 0,
    UNIQUE (order_id, line_no),
    UNIQUE (order_line_id, order_id, item_id),
    CONSTRAINT order_matches_requisition FOREIGN KEY (requisition_line_id, item_id)
        REFERENCES purchasing.purchase_requisition_line (requisition_line_id, item_id),
    CONSTRAINT received_within_ordered CHECK (received_quantity BETWEEN 0 AND quantity)
);

CREATE INDEX ix_purchase_order_line_requisition ON purchasing.purchase_order_line (requisition_line_id);
CREATE INDEX ix_purchase_order_line_item ON purchasing.purchase_order_line (item_id);

-- Recorded after inspection. The supplier comes from the order.
CREATE TABLE purchasing.goods_receipt (
    receipt_id       INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    receipt_no       VARCHAR(24) NOT NULL UNIQUE,
    order_id         INTEGER     NOT NULL REFERENCES purchasing.purchase_order,
    location_id      INTEGER     NOT NULL REFERENCES inventory.stock_location,
    delivery_note_no VARCHAR(50) NOT NULL,
    received_on      DATE        NOT NULL,
    received_by      INTEGER     NOT NULL REFERENCES core.employee,
    inspected_by     INTEGER     REFERENCES core.employee,
    notes            TEXT,
    UNIQUE (receipt_id, order_id, location_id)
);

CREATE INDEX ix_goods_receipt_order ON purchasing.goods_receipt (order_id);
CREATE INDEX ix_goods_receipt_location ON purchasing.goods_receipt (location_id);
CREATE INDEX ix_goods_receipt_receiver ON purchasing.goods_receipt (received_by);
CREATE INDEX ix_goods_receipt_inspector ON purchasing.goods_receipt (inspected_by);

-- Accepted goods enter stock through their RECEIPT movement. Rejected goods never do.
-- The backend keeps billed_quantity and returned_quantity up to date.
CREATE TABLE purchasing.goods_receipt_line (
    receipt_line_id   INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    receipt_id        INTEGER       NOT NULL,
    line_no           INTEGER       NOT NULL CHECK (line_no > 0),
    order_id          INTEGER       NOT NULL,
    order_line_id     INTEGER       NOT NULL,
    item_id           INTEGER       NOT NULL,
    location_id       INTEGER       NOT NULL,
    accepted_quantity NUMERIC(12,3) NOT NULL CHECK (accepted_quantity >= 0 AND accepted_quantity <> 'NaN'),
    rejected_quantity NUMERIC(12,3) NOT NULL DEFAULT 0 CHECK (rejected_quantity >= 0 AND rejected_quantity <> 'NaN'),
    rejection_reason  TEXT,
    movement_id       INTEGER       UNIQUE,
    movement_type     VARCHAR(20)   NOT NULL DEFAULT 'RECEIPT' CHECK (movement_type = 'RECEIPT'),
    billed_quantity   NUMERIC(12,3) NOT NULL DEFAULT 0,
    returned_quantity NUMERIC(12,3) NOT NULL DEFAULT 0,
    UNIQUE (receipt_id, line_no),
    UNIQUE (receipt_line_id, order_id, item_id),
    CONSTRAINT receipt_line_matches_receipt FOREIGN KEY (receipt_id, order_id, location_id)
        REFERENCES purchasing.goods_receipt (receipt_id, order_id, location_id),
    CONSTRAINT receipt_line_matches_order FOREIGN KEY (order_line_id, order_id, item_id)
        REFERENCES purchasing.purchase_order_line (order_line_id, order_id, item_id),
    CONSTRAINT receipt_line_matches_movement FOREIGN KEY (movement_id, movement_type, location_id, item_id, accepted_quantity)
        REFERENCES inventory.stock_movement (movement_id, movement_type, location_id, item_id, quantity),
    CONSTRAINT receipt_line_not_empty CHECK (accepted_quantity + rejected_quantity > 0),
    CONSTRAINT accepted_goods_have_movement CHECK ((accepted_quantity > 0) = (movement_id IS NOT NULL)),
    CONSTRAINT rejection_has_reason CHECK (rejected_quantity = 0 OR rejection_reason IS NOT NULL),
    CONSTRAINT billed_within_accepted CHECK (billed_quantity BETWEEN 0 AND accepted_quantity),
    CONSTRAINT returned_within_accepted CHECK (returned_quantity BETWEEN 0 AND accepted_quantity)
);

CREATE INDEX ix_goods_receipt_line_order ON purchasing.goods_receipt_line (order_line_id);

-- The backend keeps paid_amount, credited_amount and refunded_amount up to date.
-- Balance due = total - credited - paid + refunded.
CREATE TABLE purchasing.supplier_invoice (
    invoice_id      INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    invoice_no      VARCHAR(50)   NOT NULL,
    order_id        INTEGER       NOT NULL,
    supplier_id     INTEGER       NOT NULL,
    currency_code   VARCHAR(3)    NOT NULL,
    issued_on       DATE          NOT NULL,
    due_on          DATE          NOT NULL,
    subtotal_amount NUMERIC(22,2) NOT NULL CHECK (subtotal_amount >= 0 AND subtotal_amount <> 'NaN'),
    tax_amount      NUMERIC(22,2) NOT NULL CHECK (tax_amount >= 0 AND tax_amount <> 'NaN'),
    total_amount    NUMERIC(22,2) GENERATED ALWAYS AS (subtotal_amount + tax_amount) STORED,
    paid_amount     NUMERIC(22,2) NOT NULL DEFAULT 0,
    credited_amount NUMERIC(22,2) NOT NULL DEFAULT 0,
    refunded_amount NUMERIC(22,2) NOT NULL DEFAULT 0,
    status          VARCHAR(10)   NOT NULL DEFAULT 'RECEIVED' CHECK (status IN ('RECEIVED', 'APPROVED', 'DISPUTED', 'CANCELLED')),
    recorded_by     INTEGER       NOT NULL REFERENCES core.employee,
    approved_by     INTEGER       REFERENCES core.employee,
    UNIQUE (supplier_id, invoice_no),
    UNIQUE (invoice_id, order_id),
    UNIQUE (invoice_id, supplier_id, currency_code),
    CONSTRAINT invoice_matches_order FOREIGN KEY (order_id, supplier_id, currency_code)
        REFERENCES purchasing.purchase_order (order_id, supplier_id, currency_code),
    CONSTRAINT due_after_issue CHECK (due_on >= issued_on),
    CONSTRAINT approved_invoice_has_approver CHECK (status <> 'APPROVED' OR approved_by IS NOT NULL),
    CONSTRAINT paid_invoice_has_approver CHECK (paid_amount = 0 OR approved_by IS NOT NULL),
    CONSTRAINT paid_within_total CHECK (paid_amount BETWEEN 0 AND subtotal_amount + tax_amount),
    CONSTRAINT credited_within_total CHECK (credited_amount BETWEEN 0 AND subtotal_amount + tax_amount),
    CONSTRAINT refunded_within_overpaid CHECK (refunded_amount BETWEEN 0
        AND GREATEST(paid_amount + credited_amount - subtotal_amount - tax_amount, 0))
);

CREATE INDEX ix_supplier_invoice_order ON purchasing.supplier_invoice (order_id);
CREATE INDEX ix_supplier_invoice_recorder ON purchasing.supplier_invoice (recorded_by);
CREATE INDEX ix_supplier_invoice_approver ON purchasing.supplier_invoice (approved_by);

-- Each line bills goods from one receipt line, so order, receipt and invoice can be compared.
CREATE TABLE purchasing.supplier_invoice_line (
    invoice_line_id INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    invoice_id      INTEGER       NOT NULL,
    line_no         INTEGER       NOT NULL CHECK (line_no > 0),
    order_id        INTEGER       NOT NULL,
    receipt_line_id INTEGER       NOT NULL,
    item_id         INTEGER       NOT NULL,
    quantity        NUMERIC(12,3) NOT NULL CHECK (quantity > 0 AND quantity <> 'NaN'),
    unit_price      NUMERIC(12,2) NOT NULL CHECK (unit_price >= 0 AND unit_price <> 'NaN'),
    tax_rate        NUMERIC(5,2)  NOT NULL CHECK (tax_rate BETWEEN 0 AND 100),
    UNIQUE (invoice_id, line_no),
    CONSTRAINT invoice_line_matches_invoice FOREIGN KEY (invoice_id, order_id)
        REFERENCES purchasing.supplier_invoice (invoice_id, order_id),
    CONSTRAINT invoice_line_matches_receipt FOREIGN KEY (receipt_line_id, order_id, item_id)
        REFERENCES purchasing.goods_receipt_line (receipt_line_id, order_id, item_id)
);

CREATE INDEX ix_supplier_invoice_line_receipt ON purchasing.supplier_invoice_line (receipt_line_id);

-- Reduces what we owe on an invoice. A row with reverses_credit_note_id cancels that note.
CREATE TABLE purchasing.supplier_credit_note (
    credit_note_id          INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    credit_note_no          VARCHAR(50)   NOT NULL,
    invoice_id              INTEGER       NOT NULL,
    order_id                INTEGER       NOT NULL,
    issued_on               DATE          NOT NULL,
    reason                  TEXT          NOT NULL,
    subtotal_amount         NUMERIC(22,2) NOT NULL CHECK (subtotal_amount >= 0 AND subtotal_amount <> 'NaN'),
    tax_amount              NUMERIC(22,2) NOT NULL CHECK (tax_amount >= 0 AND tax_amount <> 'NaN'),
    recorded_by             INTEGER       NOT NULL REFERENCES core.employee,
    reverses_credit_note_id INTEGER       UNIQUE,
    UNIQUE (invoice_id, credit_note_no),
    UNIQUE (credit_note_id, invoice_id, subtotal_amount, tax_amount),
    UNIQUE (credit_note_id, order_id),
    CONSTRAINT credit_note_matches_invoice FOREIGN KEY (invoice_id, order_id)
        REFERENCES purchasing.supplier_invoice (invoice_id, order_id),
    CONSTRAINT reversal_matches_credit_note FOREIGN KEY (reverses_credit_note_id, invoice_id, subtotal_amount, tax_amount)
        REFERENCES purchasing.supplier_credit_note (credit_note_id, invoice_id, subtotal_amount, tax_amount)
);

CREATE INDEX ix_supplier_credit_note_employee ON purchasing.supplier_credit_note (recorded_by);

-- Accepted goods sent back to the supplier, with their PURCHASE_RETURN movement.
-- credit_note_id is filled in when the supplier's credit note arrives.
CREATE TABLE purchasing.purchase_return (
    return_id       INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    order_id        INTEGER       NOT NULL,
    receipt_line_id INTEGER       NOT NULL,
    item_id         INTEGER       NOT NULL,
    location_id     INTEGER       NOT NULL,
    quantity        NUMERIC(12,3) NOT NULL,
    movement_id     INTEGER       NOT NULL UNIQUE,
    movement_type   VARCHAR(20)   NOT NULL DEFAULT 'PURCHASE_RETURN' CHECK (movement_type = 'PURCHASE_RETURN'),
    reason          TEXT          NOT NULL,
    credit_note_id  INTEGER,
    CONSTRAINT return_matches_credit_note FOREIGN KEY (credit_note_id, order_id)
        REFERENCES purchasing.supplier_credit_note (credit_note_id, order_id),
    CONSTRAINT return_matches_receipt FOREIGN KEY (receipt_line_id, order_id, item_id)
        REFERENCES purchasing.goods_receipt_line (receipt_line_id, order_id, item_id),
    CONSTRAINT return_matches_movement FOREIGN KEY (movement_id, movement_type, location_id, item_id, quantity)
        REFERENCES inventory.stock_movement (movement_id, movement_type, location_id, item_id, quantity)
);

CREATE INDEX ix_purchase_return_receipt ON purchasing.purchase_return (receipt_line_id);
CREATE INDEX ix_purchase_return_credit_note ON purchasing.purchase_return (credit_note_id);

-- Money paid to a supplier (PAYMENT) or received back (REFUND). A row with reverses_payment_id cancels that row.
-- The backend adds to allocated_amount with each allocation.
CREATE TABLE purchasing.supplier_payment (
    payment_id          INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    payment_no          VARCHAR(32)   NOT NULL UNIQUE,
    supplier_id         INTEGER       NOT NULL REFERENCES core.supplier,
    payment_type        VARCHAR(10)   NOT NULL DEFAULT 'PAYMENT' CHECK (payment_type IN ('PAYMENT', 'REFUND')),
    paid_on             DATE          NOT NULL,
    payment_method      VARCHAR(15)   NOT NULL CHECK (payment_method IN ('BANK_TRANSFER', 'EFT', 'CHECK', 'CREDIT_CARD', 'CASH')),
    bank_reference      VARCHAR(64),
    currency_code       VARCHAR(3)    NOT NULL CHECK (currency_code ~ '^[A-Z]{3}$'),
    amount              NUMERIC(22,2) NOT NULL CHECK (amount > 0 AND amount <> 'NaN'),
    allocated_amount    NUMERIC(22,2) NOT NULL DEFAULT 0,
    recorded_by         INTEGER       NOT NULL REFERENCES core.employee,
    reverses_payment_id INTEGER       UNIQUE,
    UNIQUE (payment_id, supplier_id, currency_code),
    UNIQUE (payment_id, supplier_id, currency_code, payment_type, amount),
    CONSTRAINT reversal_matches_payment FOREIGN KEY (reverses_payment_id, supplier_id, currency_code, payment_type, amount)
        REFERENCES purchasing.supplier_payment (payment_id, supplier_id, currency_code, payment_type, amount),
    CONSTRAINT allocated_within_payment CHECK (allocated_amount BETWEEN 0 AND amount)
);

CREATE INDEX ix_supplier_payment_supplier ON purchasing.supplier_payment (supplier_id);
CREATE INDEX ix_supplier_payment_employee ON purchasing.supplier_payment (recorded_by);

-- Splits a payment over invoices of the same supplier and currency.
CREATE TABLE purchasing.supplier_payment_allocation (
    allocation_id INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    payment_id    INTEGER       NOT NULL,
    invoice_id    INTEGER       NOT NULL,
    supplier_id   INTEGER       NOT NULL,
    currency_code VARCHAR(3)    NOT NULL,
    amount        NUMERIC(22,2) NOT NULL CHECK (amount > 0 AND amount <> 'NaN'),
    CONSTRAINT allocation_matches_payment FOREIGN KEY (payment_id, supplier_id, currency_code)
        REFERENCES purchasing.supplier_payment (payment_id, supplier_id, currency_code),
    CONSTRAINT allocation_matches_invoice FOREIGN KEY (invoice_id, supplier_id, currency_code)
        REFERENCES purchasing.supplier_invoice (invoice_id, supplier_id, currency_code)
);

CREATE INDEX ix_payment_allocation_payment ON purchasing.supplier_payment_allocation (payment_id);
CREATE INDEX ix_payment_allocation_invoice ON purchasing.supplier_payment_allocation (invoice_id);

-- Posted records are final. Where columns are listed, only the running totals and later links can change.
CREATE TRIGGER keep_goods_receipt BEFORE UPDATE OR DELETE OR TRUNCATE ON purchasing.goods_receipt
FOR EACH STATEMENT EXECUTE FUNCTION core.block_change();

CREATE TRIGGER keep_goods_receipt_line
BEFORE UPDATE OF receipt_id, line_no, order_id, order_line_id, item_id, location_id, accepted_quantity,
    rejected_quantity, rejection_reason, movement_id, movement_type OR DELETE OR TRUNCATE ON purchasing.goods_receipt_line
FOR EACH STATEMENT EXECUTE FUNCTION core.block_change();

-- A supplier invoice can't be deleted: cancel it instead. Its lines can be added, but not changed or deleted.
CREATE TRIGGER keep_supplier_invoice BEFORE DELETE OR TRUNCATE ON purchasing.supplier_invoice
FOR EACH STATEMENT EXECUTE FUNCTION core.block_change();

-- Until approval, the header can be corrected, for example when lines are added later.
-- Once approved, only the running totals and status can change.
CREATE TRIGGER keep_approved_supplier_invoice
BEFORE UPDATE OF invoice_no, order_id, supplier_id, currency_code, issued_on, due_on, subtotal_amount, tax_amount,
    recorded_by, approved_by ON purchasing.supplier_invoice
FOR EACH ROW WHEN (OLD.approved_by IS NOT NULL) EXECUTE FUNCTION core.block_change();

CREATE TRIGGER keep_supplier_invoice_line BEFORE UPDATE OR DELETE OR TRUNCATE ON purchasing.supplier_invoice_line
FOR EACH STATEMENT EXECUTE FUNCTION core.block_change();

CREATE TRIGGER keep_supplier_credit_note BEFORE UPDATE OR DELETE OR TRUNCATE ON purchasing.supplier_credit_note
FOR EACH STATEMENT EXECUTE FUNCTION core.block_change();

CREATE TRIGGER keep_purchase_return
BEFORE UPDATE OF order_id, receipt_line_id, item_id, location_id, quantity, movement_id, movement_type, reason
    OR DELETE OR TRUNCATE ON purchasing.purchase_return
FOR EACH STATEMENT EXECUTE FUNCTION core.block_change();

CREATE TRIGGER keep_supplier_payment
BEFORE UPDATE OF payment_no, supplier_id, payment_type, paid_on, payment_method, bank_reference, currency_code,
    amount, recorded_by, reverses_payment_id OR DELETE OR TRUNCATE ON purchasing.supplier_payment
FOR EACH STATEMENT EXECUTE FUNCTION core.block_change();

CREATE TRIGGER keep_payment_allocation BEFORE UPDATE OR DELETE OR TRUNCATE ON purchasing.supplier_payment_allocation
FOR EACH STATEMENT EXECUTE FUNCTION core.block_change();
