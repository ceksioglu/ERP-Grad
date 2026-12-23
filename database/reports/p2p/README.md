# Weekly purchasing report

A read-only PostgreSQL query that shows where each purchase order stands in the Purchase to Pay cycle: how much was ordered, received, rejected and returned, whether its invoices pass the three-way match, what was paid that week and what is still owed.

An order is listed when something happened to it in the week: it was ordered, goods were received or returned to the supplier, an invoice or a credit note (or a credit note's reversal) was issued, or money moved (a payment, a refund or a reversal). So an order whose only activity in the week was a return or a credit note is still listed. Draft and cancelled orders are left out. Cancelled invoices don't count toward `invoices`, `invoiced_total`, `balance_due` or `three_way_match`, but money that moved on them before or after they were cancelled (a payment, a refund or a reversal) still counts in `paid_this_week`, because that money really moved. The week runs from Monday (inclusive) to the next Monday (exclusive). `week_start` must be a Monday: any other day stops the report with the error `week_start must be a Monday, not Tuesday 2026-12-08` (for example).

Columns ending in `_this_week` cover the week only. The others show each order as it stands when the report runs, so running last month's week today shows today's balances.

| Column | Meaning |
| --- | --- |
| `order_no`, `supplier_code`, `order_status`, `ordered_on`, `currency_code` | The order |
| `ordered_qty` | Quantity ordered, all lines, in each item's unit |
| `accepted_qty`, `rejected_qty` | Passed and failed inspection, all receipts so far. Only accepted goods entered stock |
| `returned_qty` | Accepted goods sent back to the supplier so far |
| `accepted_this_week` | Accepted on receipts dated in the week |
| `ordered_net` | Order value before tax |
| `invoices` | Invoices that aren't cancelled |
| `three_way_match` | `MATCHED` (every invoice has lines and they all match), `VARIANCE` (a line doesn't match), `INCOMPLETE` (the lines there match, but at least one invoice has no lines yet, so the API doesn't call it matched), `NO LINES YET` (no invoice has lines) or `NOT INVOICED`. Same rule as `GET /api/supplier-invoices/{id}/three-way-match` (PUR-12): billed no more than accepted minus returned (returns settled by a credit note no longer count as billed), at the order price or within the tolerance (the lower of 1.00 TRY and 0.5% of the line), or with credit notes that take off everything billed above that and the VAT on it |
| `awaiting_approval`, `disputed` | Invoices in `RECEIVED` or `DISPUTED` status |
| `invoiced_total` | Invoice totals including tax |
| `paid_this_week` | Payments minus refunds dated in the week. A reversal in the week undoes the payment or refund it cancels |
| `balance_due` | Still owed: total - credited - paid + refunded |
| `currency_paid_this_week`, `currency_balance_due` | The two columns above summed over the listed orders of each currency |

## Run it

On a database built by `dotnet run --project src/Erp.Migrator -- --seed` (the one `docker compose up -d` starts), in Git Bash or any shell with `psql`:

```sh
export PGHOST=127.0.0.1 PGPORT=5433 PGDATABASE=erp PGUSER=erp
PGOPTIONS='-c default_transaction_read_only=on' psql -X -v ON_ERROR_STOP=1 \
  -v week_start=2026-12-07 -f database/reports/p2p/weekly_purchasing.sql
```

`psql` asks for the password (`erp_local` in `docker-compose.yml`). The `PGOPTIONS` line makes the session read-only, so the report can't change anything.

Without `psql` on your computer, use the one inside the database container, from the repository folder:

```sh
docker compose exec -T db psql -X -U erp -d erp -v ON_ERROR_STOP=1 -v week_start=2026-12-07 \
  -c 'SET default_transaction_read_only = on' -f - < database/reports/p2p/weekly_purchasing.sql
```

In pgAdmin or DBeaver, paste the file and replace `:'week_start'` with a date in quotes, such as `'2026-12-07'`.

With the sample data, `week_start=2026-11-09` lists four orders: `PO-2026-0005`, placed that week, and three earlier orders whose goods arrived that week. After running `src/Erp.Purchasing/Demo/p2p-demo.sh`, the current week shows the demo's order: 10 ordered, 8 accepted, 2 rejected, `MATCHED`, paid and with nothing left to pay.

## How it is checked

`tests/Erp.IntegrationTests/Purchasing/WeeklyReportTests.cs` builds orders through the API (fully paid, invoiced above the order price, paid and then reversed, not yet received, and a draft), runs this file, and checks each row against what the API returns for the same order: quantities, match result, invoice totals, payments and balance due. A week with no activity must come back empty.

## In the presentation

Run the report for the current week, then run the demo script, then run the report again: a new row appears with the order received, matched and paid. Reverse the payment with `POST /api/supplier-payments/{id}/reverse` in Swagger and run it once more: `paid_this_week` drops to 0 and `balance_due` returns to the invoice total.

See [p2p-data-dictionary.md](../../docs/p2p-data-dictionary.md) for every table and column the report reads.
