# Erp.Sales: Order to Cash

Owner: **gmgunel**. Schema: `sales`. Writes need `ErpPolicies.WriteSales` (Sales or Admin).

This folder is yours, with `tests/Erp.IntegrationTests/Sales/`. Don't change files outside them: [backend-guide.md, section 0](../../docs/backend-guide.md#0-your-module-and-the-foundation) says what's yours and what to do when you need something else.

## Released screens

The shared React application on `main` includes `/sales/orders`, `/sales/shipment-documents` and `/sales/weekly-report`. From an order, use its shipment, invoice, return, credit and payment screens, including the numbered shipment label and payment receipt. The old standalone Sales preview is retired. The weekly report measures confirmed order intake (net of tax), not invoices, revenue or cash; see [its SQL report](../../database/reports/o2c/README.md).

The physical-return confirmation warns about earlier active financial-only credits that may cap the credit in net or VAT. If a check fails or is slow, the generic warning can be acknowledged for that exact return without repeatedly asking; newly found positive credits or changed known evidence still require confirmation. It is advisory, not an exact quote: the server validates and posts the return. Correct a mistaken prior financial-only credit before recording the physical return where the reversal rules permit it.

## Start

1. Work from current `main`: branch each feature from it and open a pull request into `main` (guide, section 0).
2. Read [docs/backend-guide.md](../../docs/backend-guide.md) and the Order to Cash section of [backend-rules.md](../../database/docs/backend-rules.md).
3. In `Data/tables.txt`, list `schema sales` and the shared tables you read (`table core.customer`, `table core.item`, …), then run `scripts/scaffold.sh Sales`.
4. Register your context, errors, handlers, queries and `ISalesPlanning` in `SalesModule.AddServices` (guide, section 2).

## Contracts

| | Contract | What for |
|---|---|---|
| You build | `ISalesPlanning` | MFG-8: P2M adds or takes back a planned quantity on an order line within its command. Sales updates the running total atomically and rejects totals outside zero to ordered quantity. |
| You call | `IStockPosting` | Shipments (`SaleIssue`) and returns (`SaleReturn`). The shipment or return row goes in the same command (INV-2), with the movement's date (INV-3). |
| You call | `IItemUnits` | SAL-16: marks the units a shipment names as shipped, puts them back when the shipment is reversed, and takes back the ones a return names. Called for every shipment and return, with or without serial numbers. |
| You call | `IPostingRules` | CORE-7 (no posting dates in the future) and CORE-6 (whole quantities) on lines and payments that post no stock |

Customers are master data: Sales and Admin manage them through `/api/customers`, so you don't write `core.customer` yourself.

## Read endpoints

Signed-in users can list sales orders with `GET /api/sales-orders`. Results contain order headers, newest
ID first. Use `page` (default 1) and `pageSize` (default 50, maximum 200). The response contains
`items`, `page`, `pageSize`, and `total`; a page beyond the last result has empty `items`.
Order headers and details include both the `status` code and the localized `statusLabel`.

`GET /api/sales-orders/{id}` returns the same order header fields plus `lines`, sorted by line number.
An order without lines returns an empty array; an unknown order returns 404.

## Rules you test

Every "Backend" rule starting with SAL, plus CORE-3: creating or confirming a customer order refuses an inactive customer; retiring a customer keeps confirmed history. The rule-coverage table in each CI run's summary lists the ones still without a test. When none are left, add `Sales` to `tests/complete-modules.txt` in your final pull request.

### Order cancellation (SAL-2 / P-6)

Sales and Admin may call `GET /api/sales-orders/{id}/cancellation-eligibility` for a
read-only advisory result (`canCancel`, `reasonCode`, `planNo` when a plan blocks it).
Use `POST /api/sales-orders/{id}/cancellation` with a UUID `Idempotency-Key` and
an empty body to cancel. The POST locks the order and repeats every check; the
earlier GET is not permission to cancel.

Only a confirmed order with zero unreversed shipped quantity and no billing
history is eligible. Reversing all unbilled shipments may restore eligibility;
a partially reversed order, a billed return, and an invoice history remain
blocked. The shipment and reversal audit records are never removed. Any open
linked plan blocks cancellation; a closed linked plan blocks it if it received
goods or still has unfinished orders. A closed empty plan or an absent link can
permit it. The refusal includes the blocking plan number in EN/TR. A cancelled
order cannot be shipped or newly planned. A repeated successful request with
the same key returns its original result; a fresh-key second cancellation is
refused. Cancellation posts no stock, invoice or payment.

### Customer invoices (normal sales shipments)

`POST /api/sales-orders/{orderId}/invoices` requires Sales or Admin and a UUID
`Idempotency-Key`. Supply `invoiceNo`, `issuedOn`, `dueOn` and distinct
`lines` (`orderLineId`, `quantity`). Use the returned Location for
`GET /api/sales-orders/{orderId}/invoices/{invoiceId}`.

The confirmed order supplies currency, prices and tax rates. Each line
subtotal is rounded first; its tax is rounded separately. Only net live
shipment quantities posted on or before the issue date and not already
billed can be used. Partial shipments can be invoiced in stages, consuming
the earliest eligible quantities first. A repeated request uses the saved
receipt; other requests re-check remaining quantity under the order lock.
Returned billed units remain consumed by the original invoice; credit does not make them billable again.

Signed-in users can list an order's invoices with
`GET /api/sales-orders/{orderId}/invoices` (newest ID first, with the same pagination as orders)
and read a single invoice at the Location above. The list and detail return the status code and
its localized `statusLabel`, along with the total, amount paid and balance due. The detail also has the amounts credited
and refunded, and how much of each line came back.

### Customer payments

Use `POST /api/sales-orders/{orderId}/invoices/{invoiceId}/payments` to record money already
received, not to transfer funds. This requires Sales or Admin and a UUID `Idempotency-Key`.
Supply `paymentNo`, `paidOn` and `amount`. Partial payments are allowed; payments above the
remaining balance are refused, and retrying the same request returns its original receipt.

Signed-in users can use `GET` on the same collection to read paginated payment history,
newest ID first, with `paymentType` and its localized `paymentTypeLabel`. The Location returned
by a successful POST opens the individual receipt at `GET .../payments/{paymentId}`.
Payment reversals for mistaken receipts are separate from refunds on credits.

### Returns, credit notes and recorded refunds (SAL-17–19)

All POSTs require Sales or Admin and a UUID `Idempotency-Key`. With the base path
`/api/sales-orders/{orderId}/invoices/{invoiceId}`:

- `POST /returns` takes `creditNoteNo`, `returnedOn`, `reason`, and distinct return
  `lines` (`orderLineId`, `locationId`, `quantity`). It creates the stock returns
  and their same-invoice credit together. The invoice's original unit price and VAT
  determine the credit; cumulative rounding prevents a series of partial returns
  crediting more than was billed. Quantities must fit both the invoice line and the
  order line's available shipped quantity. A serial-numbered item needs `serialNumbers`:
  one for each unit, each shipped on that order line and still with the customer
  (`GET /api/item-units?orderLineId=…` lists them). A prior
  standalone credit is not allocated to particular items. The return credits its
  rounded billed net and VAT only up to the corresponding amounts still available
  on the invoice. Each posted return takes the available amounts in posting order;
  earlier credits are never reassigned. If both amounts are exhausted, a zero-value
  credit note still links the physical return and stock entries for audit. A return
  does not record a cash refund.
  Before confirming a new return, the shared app warns if there is an active
  standalone financial credit and checks that history again before posting.
  This is a conservative notice, not a quote: review an incorrect allowance
  before returning goods. If credit history is unavailable, the app gives an
  explicit caution and still permits the confirmed return. The posting command
  determines the amounts under its locks.
- `POST /credit-notes` takes `creditNoteNo`, `issuedOn`, `reason`, `subtotalAmount`
  and `taxAmount`. This is an independent price/amount correction with no inventory posting.
  Remaining subtotal, tax and invoice total limit the credit. Read either kind of
  credit and its linked stock rows at the returned Location, or all of the invoice's
  with `GET /credit-notes` (newest first).
- `POST /credit-notes/{creditNoteId}/reversal` reverses an eligible standalone
  credit with an immutable matching ledger entry. The command refuses reversal
  if the remaining credits would not cover the cumulative billed net or VAT of
  goods already returned, or if it would leave an unsupported refund. It never
  rewrites a posted return or moves cash or inventory.
- `POST /refunds` takes `paymentNo`, `paidOn`, and `amount`. Record only money
  already given back; the ERP never transfers funds. The maximum is the positive
  remainder of paid plus credited minus total minus already refunded. The date
  cannot precede ledger entries supporting the refund. Signed-in users can read
  its Location or see the REFUND line in the payment history.
- `POST /refunds/{refundId}/reverse` takes a new `paymentNo` and `paidOn`.
  It corrects an incorrectly recorded refund with a linked entry for the exact
  original amount, once, in an open period on or after the refund date. It
  restores the amount available for a subsequent real refund and does not
  move cash or stock. Both entries remain in history and have refund receipts.

Before billing, `POST /api/sales-orders/{orderId}/shipments/{shipmentId}/reversal`
takes `reason` and reverses the entire original movement (not merely part of it).
The original shipment remains in the audit trail and its quantity stops counting
as shipped. This endpoint does not guess shipment-to-invoice allocation: if the
sales line has any billing or return history, use the applicable post-invoice flow
or leave the ambiguous partial reversal for a separate workflow.

Cancelling an invoice releases its billed quantity for replacement. It does not
erase billing history or re-enable shipment reversal. If goods actually come back
after cancellation, issue a replacement invoice for the goods first, then record
the return and its credit against that invoice.

### Prepared shipment documents

- Prepare with `POST /api/sales-orders/{orderId}/shipment-documents`: choose the order line, stock location, planned quantity and an active employee with an unlocked Sales or Admin account. The response supplies the stable shipment number for the physical document/label. Preparation does not reserve or reduce stock.
- List an order’s prepared and completed documents with `GET /api/sales-orders/{orderId}/shipment-documents`, in document ID order. An existing order with no documents returns an empty array; an unknown order returns 404. In the response, `shipmentId` is null for prepared documents and populated for completed documents.
- Read the same document with `GET /api/sales-orders/{orderId}/shipment-documents/{documentId}`. The creator or an administrator may reassign a pending document through `POST .../{documentId}/responsibility`; the original shipment number, creator and reassignment audit history are preserved. Reassignment does not change stock.
- Only the assigned employee, using a Sales or Admin account, can complete it with `POST .../{documentId}/completion`. Supply today's shipment date, the actual quantity, no greater than the prepared quantity, and for a serial-numbered item `serialNumbers`, one for each unit (SAL-16). `GET /api/item-units?itemId=&locationId=&status=IN_STOCK` lists the ones that can go. Completion updates the existing document and records one stock issue and shipment in the same transaction. A partial actual shipment leaves the remainder on the order, not on the completed document.
- All writes require an idempotency key. A repeating key returns the original result; a second completion with a new key is refused. Completed documents cannot be reassigned.
- Assignee eligibility is rechecked at preparation, reassignment and completion. Account role and lockout are a point-in-time check, not serialized with concurrent administrative account edits.
- The retired direct `POST /api/sales-orders/{orderId}/shipments` returns `409 sales_shipment_document_required` without posting or accepting a write key. This applies to new writes only: existing shipments, read paths and reports retain their original records. Backdated shipments remain disabled.
- Use numbered shipment documents for all new shipments. To reverse a posted shipment, continue to use `POST /api/sales-orders/{orderId}/shipments/{shipmentId}/reversal`. Its serial-numbered units go back in stock where they left from.


## Shared Sales payment recovery

The shared invoice payment, refund and take-back actions use a tab-local, account-bound opaque recovery record with the original idempotency key and action/record identities. Raw payment number, date and amount are not stored by this recovery feature. Re-enter the original values after reload or sign-in; the request is sent only if the fingerprint matches. A successful response is confirmed against fresh authorized payment history before the recovery record is cleared. This is an application-managed storage safeguard, not encryption or global/cross-tab reconciliation.

Prefer HTTPS for these writes. The prototype also supports HTTP with the same SHA-256 fingerprint using the pinned fallback when Web Crypto subtle is unavailable; this does not provide HTTP transport security. A browser without secure key generation, malformed or conflicting recovery data, or another account's pending operation blocks new writes on that invoice and shows a message. Compatible previous shared raw pending records are converted on opening their invoice while recovery is supported, with their original keys retained. This is not a purge of every historical browser storage location.

A definite recognized 400/404/409/422 reply for the original key (except an idempotency key conflict) means the server refused the write; it unlocks the form. A conflict, transient, authorization or unreadable result keeps the original recovery record. If an earlier write remains unresolved, compare the exact invoice, payment number, date and amount against fresh authorized history and, if necessary, PostgreSQL before submitting anything new. Do not delete the saved recovery key or blindly submit a new payment.
