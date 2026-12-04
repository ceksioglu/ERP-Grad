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
