-- Each unit of a serial-numbered item knows where it is (INV-9): the receipt it came from, its location while it's in
-- stock, and the transfers that moved it.
ALTER TABLE production.production_receipt
    ADD CONSTRAINT receipt_with_order_and_item UNIQUE (production_receipt_id, production_order_id, item_id);
ALTER TABLE inventory.stock_transfer
    ADD CONSTRAINT transfer_with_item UNIQUE (transfer_id, item_id);

-- Both are empty where nobody knows: units from before this migration, unless the updates below can tell.
-- located_since is the day the unit got to its location, or the day that was recorded.
ALTER TABLE production.item_unit
    ADD COLUMN production_receipt_id INTEGER,
    ADD COLUMN location_id INTEGER REFERENCES inventory.stock_location,
    ADD COLUMN located_since DATE,
    ADD CONSTRAINT unit_with_item UNIQUE (item_unit_id, item_id),
    ADD CONSTRAINT unit_matches_receipt FOREIGN KEY (production_receipt_id, production_order_id, item_id)
        REFERENCES production.production_receipt (production_receipt_id, production_order_id, item_id),
    ADD CONSTRAINT only_stock_has_location CHECK (status = 'IN_STOCK' OR location_id IS NULL),
    ADD CONSTRAINT location_has_day CHECK ((location_id IS NULL) = (located_since IS NULL));

CREATE INDEX ix_item_unit_receipt ON production.item_unit (production_receipt_id);
CREATE INDEX ix_item_unit_location ON production.item_unit (location_id, item_id);

-- The units each transfer moved. Reversing the transfer moves the same units back.
CREATE TABLE production.item_unit_transfer (
    transfer_id  INTEGER NOT NULL,
    item_unit_id INTEGER NOT NULL,
    item_id      INTEGER NOT NULL,
    PRIMARY KEY (transfer_id, item_unit_id),
    CONSTRAINT moved_unit_matches_transfer FOREIGN KEY (transfer_id, item_id)
        REFERENCES inventory.stock_transfer (transfer_id, item_id),
    CONSTRAINT moved_unit_matches_unit FOREIGN KEY (item_unit_id, item_id)
        REFERENCES production.item_unit (item_unit_id, item_id)
);

CREATE INDEX ix_item_unit_transfer_unit ON production.item_unit_transfer (item_unit_id);

CREATE TRIGGER keep_item_unit_transfer BEFORE UPDATE OR DELETE OR TRUNCATE ON production.item_unit_transfer
FOR EACH STATEMENT EXECUTE FUNCTION core.block_change();

-- Units that already exist get only what is certain. A receipt, when their order has just one.
UPDATE production.item_unit u
SET production_receipt_id = r.production_receipt_id
FROM production.production_receipt r
WHERE r.production_order_id = u.production_order_id
  AND (SELECT COUNT(*) FROM production.production_receipt o WHERE o.production_order_id = u.production_order_id) = 1;

-- A location, when all of the item's stock is in one place and each unit of it has a serial number. The others stay
-- without one until somebody records it: PUT /api/item-units/{id}/location.
UPDATE production.item_unit u
SET location_id = b.location_id, located_since = CURRENT_DATE
FROM inventory.stock_balance b
WHERE u.status = 'IN_STOCK' AND b.item_id = u.item_id
  AND b.quantity_on_hand = (SELECT SUM(quantity_on_hand) FROM inventory.stock_balance WHERE item_id = u.item_id)
  AND b.quantity_on_hand = (SELECT COUNT(*) FROM production.item_unit o WHERE o.item_id = u.item_id AND o.status = 'IN_STOCK');
