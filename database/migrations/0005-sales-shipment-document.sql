-- A preparation record is separate from the immutable stock posting.
CREATE TABLE sales.shipment_document (
    document_id INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    order_id INTEGER NOT NULL,
    order_line_id INTEGER NOT NULL,
    item_id INTEGER NOT NULL,
    location_id INTEGER NOT NULL REFERENCES inventory.stock_location,
    prepared_quantity NUMERIC(12,3) NOT NULL CHECK (prepared_quantity > 0 AND prepared_quantity <> 'NaN'),
    created_by INTEGER NOT NULL REFERENCES core.employee,
    responsible_employee_id INTEGER NOT NULL REFERENCES core.employee,
    shipment_id INTEGER UNIQUE REFERENCES sales.shipment,
    actual_quantity NUMERIC(12,3),
    completed_by INTEGER REFERENCES core.employee,
    completed_on DATE,
    FOREIGN KEY (order_line_id, order_id, item_id)
        REFERENCES sales.sales_order_line (order_line_id, order_id, item_id),
    CHECK (
        (shipment_id IS NULL AND actual_quantity IS NULL AND completed_by IS NULL AND completed_on IS NULL)
        OR (shipment_id IS NOT NULL AND actual_quantity IS NOT NULL AND actual_quantity > 0
            AND actual_quantity <= prepared_quantity AND completed_by IS NOT NULL
            AND completed_by = responsible_employee_id AND completed_on IS NOT NULL)
    )
);

CREATE TABLE sales.shipment_document_reassignment (
    reassignment_id INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    document_id INTEGER NOT NULL REFERENCES sales.shipment_document,
    previous_employee_id INTEGER NOT NULL REFERENCES core.employee,
    new_employee_id INTEGER NOT NULL REFERENCES core.employee,
    changed_by INTEGER NOT NULL REFERENCES core.employee,
    changed_at TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CHECK (previous_employee_id <> new_employee_id)
);
CREATE INDEX ix_shipment_document_reassignment_document
    ON sales.shipment_document_reassignment (document_id, reassignment_id);
CREATE TRIGGER keep_shipment_document_reassignment
    BEFORE UPDATE OR DELETE OR TRUNCATE ON sales.shipment_document_reassignment
    FOR EACH STATEMENT EXECUTE FUNCTION core.block_change();
