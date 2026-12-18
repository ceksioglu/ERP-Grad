# Plan to Manufacture reports

Three reports, each one SQL file. psql runs the file, and the API runs the same query (everything before the file's `\bind` line) with the same arguments, so a report shown by the API and one run in psql can't disagree. CI runs every file in psql on the seeded database.

Run them against the same database as the API, with psql 16 or later (for `\bind`). Pass every variable; leave one empty to drop that filter. Days are `YYYY-MM-DD`.

| File | Shows | psql | API |
|---|---|---|---|
| `production-receipts.sql` | Every receipt of finished goods, the latest day first, with how much of its order had been received with it and what remained | `psql -v from= -v to= -v order_id= -v item_id= -v location_id= -f database/reports/p2m/production-receipts.sql` | `GET /api/production-receipts` |
| `late-orders.sql` | Production orders that are late, most days late first: OVERDUE (planned, released or in progress, past the planned finish) and FINISHED_LATE (completed after it) | `psql -v today= -v kind= -v item_id= -v responsible_id= -v from= -v to= -f database/reports/p2m/late-orders.sql` | `GET /api/production-orders/late` |
| `weekly-production.sql` | For one week from Monday, per item: what orders planned to finish that week, next to what was received from production that week | `psql -v week_start=2026-12-14 -f database/reports/p2m/weekly-production.sql` | `GET /api/weekly-production?weekStart=2026-12-14` |

Each file's header says what every column and variable means. A few things to know:

- **Late orders:** finished means made and received into stock, not delivered to the customer. Days late count to today for an overdue order, and to the day it was completed for one finished late. `today` empty means the database's `current_date`, but the API passes its own date, which can be another day: to compare psql with the API, pass the API's date as `today` and the same filters, against the same database. `kind` is `OVERDUE` or `FINISHED_LATE`; any other value stops the report. Cancelled orders are left out.
- **Weekly production:** an order counts as planned in the week its planned finish falls in, and a receipt as received in the week it's dated, whichever week its order was planned for. An item with only one of the two still gets a row. `week_start` must be a Monday; any other day stops the report.
- **Receipts:** each receipt counts its order's receipts up to itself before the filters, so a range of days leaves earlier receipts out of the list, not out of the count.

For the rehearsal, the sample data has receipts in November 2026 (`week_start=2026-11-02` shows one), and three open orders planned to finish by 4 December 2026, which show as overdue after that.
