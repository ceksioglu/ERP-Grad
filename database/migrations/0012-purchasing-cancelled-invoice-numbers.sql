-- PUR-9: a supplier's invoice numbers are unique among its invoices that aren't cancelled. An invoice recorded with a
-- mistake is cancelled and recorded again (PUR-17), and the supplier's document still has the same number: until now the
-- cancelled one kept it. Every number that was allowed before still is, so there is nothing to check first.
-- An exclusion constraint, because a unique constraint can't leave rows out. Like one, it stops two at the same moment.
ALTER TABLE purchasing.supplier_invoice
    DROP CONSTRAINT supplier_invoice_supplier_id_invoice_no_key,
    ADD CONSTRAINT supplier_invoice_number_used_once
        EXCLUDE USING btree (supplier_id WITH =, invoice_no WITH =) WHERE (status <> 'CANCELLED');
