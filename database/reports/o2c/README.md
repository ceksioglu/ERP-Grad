# Weekly sales order report

A read-only PostgreSQL query for order intake. It reports the **order date**, not the date the status changed. Only currently confirmed orders count; draft and cancelled orders are excluded. The week starts Monday (inclusive) and ends the following Monday (exclusive). The report requires an explicit date to be a Monday from 2000 through 2099, written as `YYYY-MM-DD`. Both the psql file and the page reject other explicit dates rather than shifting the window; if omitted, both use the current Istanbul week. The query rounds the tax-exclusive amount per line to two decimals, aggregates lines to one row per order and shows totals separately for each currency. This is not revenue, an invoice report or a cash report.

## Run on a local test database

Use a disposable database initialized with the repository schema and optional sample data. No migration is required for the report. Set local PostgreSQL connection variables first; do not put passwords in commands, repository files or screenshots.

```sh
export PGHOST=127.0.0.1
export PGPORT=5432                    # set the disposable instance's port
export PGDATABASE=erp_report_demo    # set the disposable database name
export PGUSER=erp
PGOPTIONS='-c default_transaction_read_only=on' psql -X -v ON_ERROR_STOP=1 \
  -v week_start=2026-10-26 -f database/reports/o2c/weekly_sales.sql

REPORT_PORT=57621 python3 database/reports/o2c/report.py
```

Open `http://127.0.0.1:57621/?week=2026-10-26` on the same computer. Requires Python 3.9+ and `psql` on PATH. The optional page is a loopback-only rehearsal tool, not a deployed feature; it stops after four hours or with Ctrl-C. It requires an explicitly selected local PostgreSQL database, enforces read-only mode, and should not be pointed at a live ERP database. For the seeded F5 data in the week of October 26, expect `SO-2026-0003`, one order, 9,800.00 TRY excluding tax.

## Verify

On a disposable database initialized with `Erp.Migrator --seed`, run the report regression with the same connection environment:

```sh
python3 database/reports/o2c/test_report.py
```

It exercises the documented psql entry point in a read-only session and starts the real local page to verify matching date handling and seeded content.

## Presentation

In the O2C rehearsal UI, create a new order, add a line (2 × 100 TRY), and refresh this report with the correct week selected. Draft: no new row. Confirm and refresh: a new row and +200 TRY. Ship one unit: stock changes but the report stays the same. This part needs an O2C write-enabled build and a separate test database only. It is not a claim that the current F5 main branch includes that UI workflow.

See the [current sales ERD](../../docs/o2c-current-erd.md) for the relationship on `order_id`.
