-- A serial-numbered item is made, not bought (CORE-11, P-7): only a production receipt gives each unit its serial
-- number, so a bought unit would have none.
ALTER TABLE core.item ADD CONSTRAINT serialized_not_purchasable CHECK (NOT (is_serialized AND is_purchasable));
