# ERP Grad: PR #6 local demonstration

This local integration is based on Can's shared PostgreSQL schema, at commit
`4697bf972b5a36088488fed2c0c0319482523775`. No existing database is migrated.
The overview links to local transaction screens that share one temporary,
seeded database. Work Orders is the read-only production history view; the
separate production screen posts demo transactions. No real payment is sent.
The screens are a teaching prototype, not a deployed ERP backend.

On macOS with Homebrew PostgreSQL 18, from the repository root:

```sh
PATH="$(brew --prefix postgresql@18)/bin:$PATH" bash ui/run-local-demo.sh
```

Open http://127.0.0.1:48900. Ctrl+C stops the server and temporary PostgreSQL instance.
Run with `--smoke` to check all 13 API routes, exercise transaction scenarios
over HTTP, and verify database consistency before stopping. Use `--test-o2c`
to run only the shipment regression. Both use a fresh, isolated PostgreSQL
database. The shipment regression covers sequential and concurrent replays and
a conflicting request with the same token. If ports are busy, set
`ERP_PREVIEW_BASE_PORT` to another base for the five localhost servers.

- **H2R:** add an assignment, then transfer the same employee. The previous row
  retains its position and supervisor, ending the day before the new row starts.
- **Sales shipment:** post a confirmed order line, then retry the same request.
  The original reference is returned again, without a second stock movement.
- **Sales finance:** ship two units of `O2C-FIN-101` from Demo Merkez Depo
  in Sales Shipments. Open Sales Invoices, Payments & Returns, invoice those
  two units for TRY 240 (including VAT), and record a TRY 240 payment. Return
  one unit for a TRY 120 credit and a stock receipt. Record the excess as a
  TRY 120 refund to bring the signed invoice balance back to zero. All are
  records in the demo database, not transactions with an external service.
  This example is for billed, non-serialized goods and one line per invoice;
  pre-invoice reversal, serial returns, and supplier invoices are separate workflows.
- **Work Orders:** open the read-only tab or
  `http://127.0.0.1:48900/production`. Seeded order `UE-2026-0002` shows
  material issues, a finished-goods receipt, and a serialized unit linked to
  `SO-2026-0003`. The view shows explicit serial-to-shipment links only.
- **Production:** use Start & Complete Production for the synthetic released
  work order `PR6-MFG-ORDER`. Start issues its required materials; Complete
  receives the entire batch and records the serial numbers. Repeats do not
  post extra movements. Partial output, per-operation execution and work
  order creation or cancellation are outside this demonstration.
- **Goods Receipt:** open `/goods-receipt` on the stock workflow server (link on
  the overview and on Receipt & Shipment). Choose an APPROVED or SENT purchase
  order from the dropdown, then the order line, receiving location, accepted
  quantity and supplier delivery note. Posting calls the unchanged
  `backend/p2p/post_receipt.sql` and shows stock before and after. The screen
  keeps the original receipt details in the same tab across reloads, even
  if the original purchase line has closed. Use **Retry same receipt** to
  confirm the original result, or **New receipt** after confirmation. Draft, cancelled and fully received orders are not
  listed, and the scripted `PR6-DEMO-PO` stays reserved for the stock workflow.
  `ui/goods-receipt-demo.sql` adds two APPROVED orders plus a DRAFT and a
  CANCELLED order that must stay hidden. The receiver is the demo employee
  E-0004 and the date is today; login, multi-line receipts and rejected
  quantities stay out of scope.
- **Stock workflow:** receive 8 units, ship 5, and verify 3 remain. Posting the
  receipt again is safe. The receipt backend is a single accepted-line reference
  implementation; full inspection, multi-line entry and production use are out
  of scope. See `backend/p2p/README.md`.

**Supplier Invoice / Matching** is linked on the demo dashboard. Choose a posted receipt with an accepted, unbilled quantity, record a supplier invoice, then inspect amounts and variance before approving it or recording a demo payment. Payments do not move real money. If a payment response is unconfirmed, the same tab restores the original request for manual retry, not a new payment. Browser preview and stored values use the same per-line rounding. The screen covers one receipt line per invoice; the backend supports multiple lines.

A successful Goods Receipt shows **Open this receipt in Supplier Invoice**. The new page preselects that receipt. The isolated integration regression posts a receipt, checks one stock movement, invoices it, then verifies a duplicate invoice leaves both stock and billing unchanged.

### Rehearsal: one invoice before approval

On a fresh demo, open **Supplier Invoice** and select **PUR-JURY-126** under
**Recorded invoice**. The linked receipt is **GR-JURY-126**. It starts
RECEIVED with 105.00 TRY net, 21.00 TRY VAT, and 126.00 TRY due.
Payment is disabled until approval. After approval, enter 40.00 TRY and
record one demo payment; 86.00 TRY remains due. Restart the isolated runner
for a clean rehearsal. The smoke suite verifies that the API also rejects
payment before approval and does not record a second payment on retry.

### Browser retry regression

With PostgreSQL 18 on PATH, run `bash ui/run-local-demo.sh --browser-retry`
and open the printed loopback URL in a browser once. Use a fresh run for each
test. It checks a fully received purchase line and uses a test-only relay to
withhold one successful receipt response and one successful partial-payment
response after commit. It reloads each page, replays the original request,
and verifies the stock movement and payment counts in PostgreSQL. The relay
runs only in this test mode against the isolated database.

### Sales shipment recovery

The shipment screen saves an unconfirmed request in tab-scoped storage before posting. Refreshing the tab retains its original payload and request token. A confirmed shipment reference remains visible if refreshing stock fails. The user can refresh stock without reposting. Pending requests are not replayed into a restarted demo. Run the browser-state regression with `node ui/o2c-page-test.cjs`.

### H2R department labels in assignment history

New assignments in the local demo capture the department name as recorded when
the assignment is entered, in the same transaction. Active assignments show
the current department name. Closed assignments show the captured name and
keep their original department ID. A backdated entry captures the name known
at entry time, not a reconstructed name for the effective date. Rows without
a capture still show the current master-data name; no historical labels are
invented. This is demo behavior only, not a shared-schema migration or a .NET backend change.
