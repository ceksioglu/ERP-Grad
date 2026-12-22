-- The units each customer return brought back, and the shipment each had left with (SAL-16, SAL-17). A unit that is back
-- in stock no longer points at its shipment, so this keeps the history.
ALTER TABLE sales.sales_return ADD CONSTRAINT return_with_item UNIQUE (return_id, item_id);

CREATE TABLE production.item_unit_return (
    return_id    INTEGER NOT NULL,
    item_unit_id INTEGER NOT NULL,
    item_id      INTEGER NOT NULL,
    shipment_id  INTEGER NOT NULL,
    PRIMARY KEY (return_id, item_unit_id),
    CONSTRAINT unit_returned_once_per_shipment UNIQUE (shipment_id, item_unit_id),
    CONSTRAINT returned_unit_matches_return FOREIGN KEY (return_id, item_id)
        REFERENCES sales.sales_return (return_id, item_id),
    CONSTRAINT returned_unit_matches_unit FOREIGN KEY (item_unit_id, item_id)
        REFERENCES production.item_unit (item_unit_id, item_id),
    CONSTRAINT returned_unit_matches_shipment FOREIGN KEY (shipment_id, item_id)
        REFERENCES sales.shipment (shipment_id, item_id)
);

CREATE INDEX ix_item_unit_return_unit ON production.item_unit_return (item_unit_id);

CREATE TRIGGER keep_item_unit_return BEFORE UPDATE OR DELETE OR TRUNCATE ON production.item_unit_return
FOR EACH STATEMENT EXECUTE FUNCTION core.block_change();
