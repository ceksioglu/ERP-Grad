-- PUR-9: each supplier's credit note numbers are unique, as its invoice numbers are. Until now they were unique per
-- invoice only, so the same supplier credit note could be recorded against two of that supplier's invoices.
--
-- A credit note keeps its invoice's supplier in supplier_id. The trigger fills it in from the invoice on insert, so a
-- row can't carry another supplier, and inserts that leave it out (the SQL tests) still work. Credit notes are never
-- updated (keep_supplier_credit_note), so the column can't drift from the invoice afterwards.

CREATE FUNCTION purchasing.credit_note_supplier() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    SELECT supplier_id INTO NEW.supplier_id FROM purchasing.supplier_invoice WHERE invoice_id = NEW.invoice_id;
    RETURN NEW;
END;
$$;

ALTER TABLE purchasing.supplier_credit_note ADD COLUMN supplier_id INTEGER;

-- Existing notes get their invoice's supplier. This is the one update they ever see, so the keep trigger is set aside
-- for it, inside this migration's transaction. Two notes of one supplier with the same number make the key below fail:
-- find them with
--   SELECT supplier_id, credit_note_no FROM purchasing.supplier_credit_note GROUP BY 1, 2 HAVING count(*) > 1;
ALTER TABLE purchasing.supplier_credit_note DISABLE TRIGGER keep_supplier_credit_note;
UPDATE purchasing.supplier_credit_note c
SET supplier_id = i.supplier_id
FROM purchasing.supplier_invoice i
WHERE i.invoice_id = c.invoice_id;
ALTER TABLE purchasing.supplier_credit_note ENABLE TRIGGER keep_supplier_credit_note;

CREATE TRIGGER credit_note_supplier BEFORE INSERT ON purchasing.supplier_credit_note
FOR EACH ROW EXECUTE FUNCTION purchasing.credit_note_supplier();

-- Per supplier replaces per invoice: one implies the other. The invoice_id index takes over the lookups by invoice
-- that the old key served.
ALTER TABLE purchasing.supplier_credit_note
    ALTER COLUMN supplier_id SET NOT NULL,
    ADD CONSTRAINT supplier_credit_note_supplier_id_credit_note_no_key UNIQUE (supplier_id, credit_note_no),
    DROP CONSTRAINT supplier_credit_note_invoice_id_credit_note_no_key;

CREATE INDEX ix_supplier_credit_note_invoice ON purchasing.supplier_credit_note (invoice_id);
