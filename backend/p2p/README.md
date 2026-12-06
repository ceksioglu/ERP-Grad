# Purchase receipt backend transaction

Reference entry point against the PR #6 schema. It does not create a persistent SQL
function. An application may port the same transaction to its own driver. Only use
the trusted backend with a scoped database connection; SQL access itself is not
guarded by this file.

This first slice handles one fully accepted purchase-order line. It uses the receipt
number as an idempotency key. Send the same number and payload when retrying.
A reused number with different data is rejected. APPROVED and SENT are the supported
open states. An already-posted identical request stays idempotent if the order later closes.
The caller must check both the psql exit code and JSON status.
Authentication, receiver role/business eligibility and multi-line, partial-rejection
inspection are outside this reference slice.

```sh
psql -X -qAt -d erp_test -v order_id=1 -v order_line_id=1 -v location_id=1 \
  -v received_by=1 -v received_on=2026-12-04 -v receipt_no=DEMO-001 \
  -v delivery_note_no=DN-001 -v accepted_quantity=1 -f backend/p2p/post_receipt.sql
```

## Supplier invoice intake and matching (PUR-10 / PUR-12)

The shared installer loads `supplier_invoice.sql`. After goods receipt, call
`purchasing.record_supplier_invoice(invoice_no, order_id, supplier_id, currency, issued_on, due_on, recorded_by, lines)`.
Each JSON line contains `receipt_line_id`, `quantity`, `unit_price`, and `tax_rate`.
Receipt ownership and the original order determine item, supplier and currency. Header totals
are calculated from line net amounts rounded to two decimals and tax rounded per line.
The transaction locks receipt lines before checking and incrementing cumulative billed quantities.

Read `purchasing.v_three_way_match_audit` by invoice ID. One row represents one invoice/receipt-line pair. Negative quantity variance can mean partial billing; it is not an approval decision. The price range preserves differences that would cancel out in an average. Amount variance excludes tax.

This path records an invoice as RECEIVED and does not approve, pay, move stock, support pre-receipt invoice entry, or expose a screen.
Run `psql -d <fresh-test-db> -f database/tests/run-all.sql` on a disposable installed database.

## Approve and settle a supplier invoice in the demo

After matching, the separate approval function verifies the recorded totals and requires acknowledgment of a price difference. The settlement function locks the invoice, checks its approved state and available balance, and posts one payment and allocation atomically. The UUID identifies retries; the demo records a transfer journal entry only and has no bank connection. Partial payments are supported; payment reversals/refunds, permissions and pre-receipt intake are outside this UI.
