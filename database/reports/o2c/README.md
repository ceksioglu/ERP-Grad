# Weekly sales order report

A read-only PostgreSQL query for order intake. It reports the **order date**, not the date the status changed. Only currently confirmed orders count; draft and cancelled orders are excluded. The week starts Monday (inclusive) and ends the following Monday (exclusive). The report requires an explicit date to be a Monday from 2000 through 2099, written as `YYYY-MM-DD`. The SQL report rejects other explicit dates rather than shifting the window; if omitted, it uses the current Istanbul week. The query rounds the tax-exclusive amount per line to two decimals, aggregates lines to one row per order and shows totals separately for each currency. This is not revenue, an invoice report or a cash report.

## API

`GET /api/weekly-sales?weekStart=2026-10-26` runs the same embedded SQL for signed-in readers. Omit `weekStart` for the current Istanbul week. Invalid values return `400 sales_invalid_report_week`. The response contains the week boundaries, rows keyed by `orderNo`, and separate totals for each currency. It does not return invoice or payment amounts.

## Run on a local test database

Use a disposable database initialized with the repository schema and optional sample data. No migration is required for the report. Set local PostgreSQL connection variables first; do not put passwords in commands, repository files or screenshots.

```sh
export PGHOST=127.0.0.1
export PGPORT=5432                    # set the disposable instance's port
export PGDATABASE=erp_report_demo    # set the disposable database name
export PGUSER=erp
PGOPTIONS='-c default_transaction_read_only=on' psql -X -v ON_ERROR_STOP=1 \
  -v week_start=2026-10-26 -f database/reports/o2c/weekly_sales.sql

```

For the seeded F5 data in the week of October 26, expect `SO-2026-0003`, one order, 9,800.00 TRY excluding tax.

## Verify

On a disposable database initialized with `Erp.Migrator --seed`, run the report regression with the same connection environment:

```sh
python3 database/reports/o2c/test_weekly_sales_sql.py
```

It exercises the documented psql entry point in a read-only session, including date handling and seeded content.

## Presentation

In the O2C rehearsal UI, create a new order, add a line (2 × 100 TRY), and run the SQL report with the correct week selected. Draft: no new row. Confirm and run it again: a new row and +200 TRY. Ship one unit: stock changes but the report stays the same. The shared application on `main` provides this order workflow and the report screen at `/sales/weekly-report`. Select the same Monday in the screen and SQL, and compare the new order number, net amount and currency totals on the same disposable database. Use a Sales/Admin session for writes; the report itself remains read-only. The steps are a rehearsal procedure, not evidence that every deployed environment has run it.

See the [current sales ERD](../../docs/o2c-current-erd.md) for the relationship on `order_id`.
