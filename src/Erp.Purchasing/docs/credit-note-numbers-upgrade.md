# Upgrading to migration 0006: credit note numbers per supplier

Migration `0006-purchasing-credit-note-numbers-per-supplier.sql` makes each supplier's credit note numbers unique (PUR-9). Before it, they were unique per invoice only. So a database that already has credit notes can hold two notes of one supplier, on two of its invoices, with the same number. The new key can't be added while such a pair exists.

## What the migration does with them

It never renumbers or deletes a credit note: they are posted documents. Before it changes anything, it looks for clashes on the old schema, joining each note to its invoice for the supplier. If it finds any, it stops with `unique_violation` and names each one:

```
Migration 0006 stopped, and changed nothing: these credit notes share a number with another note of the same supplier.
supplier T-0001 (id 1), credit note number 'IAD-7': credit notes 1, 2 on invoices FAT-KZY-2026-0101, FAT-KZY-EXTRA
```

The whole migration runs in one transaction, so nothing changes: no column, no key, no trigger, and 0006 isn't recorded as run. Keep running the previous version of the API until the cases are decided and the migrator has run: this version reads `supplier_id`, which the old schema doesn't have. Step 2 below uses the previous version's reversal, which is what a database on the old schema runs anyway.

## Check before upgrading

Run this on the database before deploying. It reads only, and finds what the migration would stop on:

```sql
SELECT s.supplier_code, i.supplier_id, c.credit_note_no,
       string_agg(c.credit_note_id::TEXT, ', ' ORDER BY c.credit_note_id) AS credit_note_ids,
       string_agg(i.invoice_no, ', ' ORDER BY c.credit_note_id) AS invoice_nos
FROM purchasing.supplier_credit_note c
JOIN purchasing.supplier_invoice i ON i.invoice_id = c.invoice_id
JOIN core.supplier s ON s.supplier_id = i.supplier_id
GROUP BY s.supplier_code, i.supplier_id, c.credit_note_no
HAVING count(*) > 1
ORDER BY i.supplier_id, c.credit_note_no;
```

No rows: the upgrade goes through. Each row is a case for Accounting.

## How Accounting decides each case

For each row, Accounting compares the notes with the supplier's documents (and asks the supplier when the papers don't settle it). There are three outcomes:

1. **Two real credit notes, one typed with the wrong number.** The note keeps its amounts, invoice and returns. Only its number is corrected to the one printed on the supplier's document.
2. **One credit note entered twice, on two invoices.** The wrong entry is reversed in the app first (`POST /api/supplier-invoices/{id}/credit-notes/{noteId}/reverse`), so the invoice's balance and the payment hold are right again and the history stays. The reversed entry still holds the number, so it then gets a corrected number that says what it is, such as `IAD-7-DUP`.
3. **The supplier really issued two notes with one number.** Accounting asks the supplier for a reference that tells them apart, and one note is renumbered with it, such as `IAD-7/2`.

Nothing is deleted in any case, and amounts, dates and links never change: only `credit_note_no`, and only for the notes Accounting named.

## Making the correction

Credit notes are insert-only (`keep_supplier_credit_note`), so a number is corrected with a one-off script. The database owner runs it, only after Accounting has signed off on each line. Keep the script and the sign-off together, for example in the issue for the upgrade. One `UPDATE` for each note, naming its id and its current number, so it changes exactly that row:

```sql
BEGIN;
ALTER TABLE purchasing.supplier_credit_note DISABLE TRIGGER keep_supplier_credit_note;
-- Case 1, signed off by <name>, <date>: the supplier's document says IAD-7A.
UPDATE purchasing.supplier_credit_note SET credit_note_no = 'IAD-7A' WHERE credit_note_id = 2 AND credit_note_no = 'IAD-7';
ALTER TABLE purchasing.supplier_credit_note ENABLE TRIGGER keep_supplier_credit_note;
COMMIT;
```

Check that each `UPDATE` reports `UPDATE 1`. Then run the check above again (it should return no rows), and run the migrator. A reversal made earlier (`IAD-7-R`) keeps its own number: it's a separate note and its number is already unique.

`CreditNoteNumberUpgradeTests` builds a database as it was before 0006, with credit notes on the old schema, and checks both paths: an upgrade with no clashes keeps every note as it was, and an upgrade with a clash stops, changes nothing, and goes through once the correction above has run.
