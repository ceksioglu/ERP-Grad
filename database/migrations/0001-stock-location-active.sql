-- A stock location can be retired. The backend refuses new movements at an inactive location,
-- and refuses to deactivate one that still holds stock.
ALTER TABLE inventory.stock_location ADD COLUMN is_active BOOLEAN NOT NULL DEFAULT TRUE;
