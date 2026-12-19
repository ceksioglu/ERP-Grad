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

Credit notes are insert-only (`keep_supplier_credit_note`), so a number is corrected with a one-off script. The database owner runs it, only after Accounting has signed off on each line. Keep the script and the sign-off together, for example in the issue for the upgrade.

The script is one transaction, and it commits only if every correction is right:

- It locks the credit note table first, so nobody records or reverses a credit note while it runs. Reads go on as usual.
- Each correction names the note's id and its current number, and must change exactly one row. If any line changes none (wrong id, or the number isn't what Accounting saw) or more than one, the script stops and the whole batch rolls back.
- Before committing, it runs the duplicate check again, and rolls back if a clash is left.

```sql
BEGIN;
-- Pause writes to credit notes until this commits or rolls back.
LOCK TABLE purchasing.supplier_credit_note IN EXCLUSIVE MODE;
ALTER TABLE purchasing.supplier_credit_note DISABLE TRIGGER keep_supplier_credit_note;

DO $$
DECLARE
    fix RECORD;
    changed INTEGER;
BEGIN
    -- One row per correction Accounting signed off: (credit_note_id, current number, corrected number).
    FOR fix IN SELECT * FROM (VALUES
        (2, 'IAD-7', 'IAD-7A')  -- Case 1, signed off by <name>, <date>: the supplier's document says IAD-7A.
    ) AS corrections (credit_note_id, old_no, new_no)
    LOOP
        UPDATE purchasing.supplier_credit_note SET credit_note_no = fix.new_no
        WHERE credit_note_id = fix.credit_note_id AND credit_note_no = fix.old_no;
        GET DIAGNOSTICS changed = ROW_COUNT;
        IF changed <> 1 THEN
            RAISE EXCEPTION 'Credit note % (%): % rows changed, not 1. Nothing is committed.', fix.credit_note_id, fix.old_no, changed;
        END IF;
    END LOOP;

    -- The duplicate check from above: nothing may be left for migration 0006 to stop on.
    IF EXISTS (
        SELECT 1
        FROM purchasing.supplier_credit_note c
        JOIN purchasing.supplier_invoice i ON i.invoice_id = c.invoice_id
        GROUP BY i.supplier_id, c.credit_note_no
        HAVING count(*) > 1
    ) THEN
        RAISE EXCEPTION 'Credit note numbers still clash after the corrections. Nothing is committed.';
    END IF;
END;
$$;

ALTER TABLE purchasing.supplier_credit_note ENABLE TRIGGER keep_supplier_credit_note;
COMMIT;
```

Run it with `psql -v ON_ERROR_STOP=1 -f <file>`, so psql stops at the first error. The transaction is rolled back then, and nothing is changed: no number, and the keep trigger is still on. (Without `ON_ERROR_STOP` it rolls back too: PostgreSQL turns the `COMMIT` of a failed transaction into a rollback.) Fix the line it names with Accounting and run the whole script again.

Once it commits, run the read-only check above once more: it should return no rows. Then run the migrator. A reversal made earlier (`IAD-7-R`) keeps its own number: it's a separate note and its number is already unique.

## The delivery database

The delivery database is a clean install: `install.sql`, or the migrator with `--seed`, from this branch, with its sample data. The sample data has no supplier credit notes, so the check returns no rows and 0006 has nothing to stop on. These steps are only for a database that already has credit notes recorded under the old rule, such as an earlier rehearsal copy that you decide to upgrade instead of reinstalling.

`CreditNoteNumberUpgradeTests` builds a database as it was before 0006, with credit notes on the old schema, and checks both paths: an upgrade with no clashes keeps every note as it was, and an upgrade with a clash stops, changes nothing, and goes through once the correction above has run. It runs this script too: a batch with one wrong line is rolled back whole, and the right batch commits.
