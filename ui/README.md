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
Run with `--smoke` to check all 12 API routes, exercise transaction scenarios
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
- **Stock workflow:** receive 8 units, ship 5, and verify 3 remain. Posting the
  receipt again is safe. The receipt backend is a single accepted-line reference
  implementation; full inspection, multi-line entry and production use are out
  of scope. See `backend/p2p/README.md`.

**Supplier Invoice / Matching** is linked on the demo dashboard. Choose one of the two synthetic receipts, record a supplier invoice, then inspect amounts and variance without approving or paying it. Browser preview and stored values use the same per-line rounding. The screen covers one receipt line per invoice; the backend supports multiple lines.
