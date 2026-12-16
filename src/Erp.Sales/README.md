# Erp.Sales: Order to Cash

Owner: **gmgunel**. Schema: `sales`. Writes need `ErpPolicies.WriteSales` (Sales or Admin).

This folder is yours, with `tests/Erp.IntegrationTests/Sales/`. Don't change files outside them: [backend-guide.md, section 0](../../docs/backend-guide.md#0-your-module-and-the-foundation) says what's yours and what to do when you need something else.

## Start

1. Work from `cycle/o2c`: branch each feature from it and open a pull request into it (guide, section 0).
2. Read [docs/backend-guide.md](../../docs/backend-guide.md) and the Order to Cash section of [backend-rules.md](../../database/docs/backend-rules.md).
3. In `Data/tables.txt`, list `schema sales` and the shared tables you read (`table core.customer`, `table core.item`, …), then run `scripts/scaffold.sh Sales`.
4. Register your context, errors, handlers, queries and `ISalesPlanning` in `SalesModule.AddServices` (guide, section 2).

## Contracts

| | Contract | What for |
|---|---|---|
| You build | `ISalesPlanning` | MFG-8: P2M adds or takes back a planned quantity on an order line within its command. Sales updates the running total atomically and rejects totals outside zero to ordered quantity. |
| You call | `IStockPosting` | Shipments (`SaleIssue`) and returns (`SaleReturn`). The shipment or return row goes in the same command (INV-2), with the movement's date (INV-3). |
| You call | `IItemUnits` | SAL-16: the serial numbers a shipment of a serialized item sends. A stand-in until P2M builds it. |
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

Every "Backend" rule starting with SAL, plus CORE-3: a new order refuses an inactive customer. The rule-coverage table in each CI run's summary lists the ones still without a test. When none are left, add `Sales` to `tests/complete-modules.txt` in your final pull request.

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
Serialized and returned shipments, credit notes and payments are excluded.
