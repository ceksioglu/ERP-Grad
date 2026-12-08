# ERP-Grad

A PostgreSQL database for a furniture company. All four business cycles share the same items, people and stock:

| Cycle | What it covers | Schemas |
| --- | --- | --- |
| Order to Cash (O2C) | Customer orders, shipments, returns, invoices, payments | `sales` |
| Plan to Manufacture (P2M) | Recipes, production plans, production orders | `engineering`, `planning`, `production` |
| Purchase to Pay (P2P) | Requisitions, purchase orders, deliveries, supplier invoices, payments | `purchasing` |
| Hire to Retire (H2R) | Employment, positions, supervisors, salaries | `hr` |

Shared data is in `core` (items, customers, suppliers, employees) and `inventory` (stock).

```mermaid
flowchart LR
    order[Customer order] --> plan[Production plan]
    plan --> request[Purchase requisition]
    request --> purchase[Purchase order]
    purchase --> receipt[Goods receipt]
    receipt --> stock[(Stock)]
    receipt --> bill[Supplier invoice]
    bill --> pay[Supplier payment]
    plan --> work[Production order]
    stock -- materials --> work
    work -- finished goods --> stock
    stock --> shipment[Shipment]
    order --> shipment
    shipment --> invoice[Customer invoice]
    invoice --> payment[Customer payment]
```

## Install

You need PostgreSQL with the `btree_gist` extension. The Windows and Mac installers include it. On Linux it may be in the `postgresql-contrib` package. Tested on PostgreSQL 18.

```
createdb erp
psql -d erp -f database/install.sql
```

This includes sample data. Add `-v schema_only=1` to leave it out. The script needs an empty database, so to start again, run `dropdb erp` first.

## Test

```
psql -d erp -f database/tests/run-all.sql
database/tests/concurrency-test.sh
```

The first command tests the database's rules and saves nothing. The second has 20 people do the same thing at once, in its own temporary database. It needs Bash, such as Git Bash on Windows.

## Backend

A .NET 10 API on top of this database. It's being built now; read [docs/backend-plan.md](docs/backend-plan.md) for the design, owners and schedule.

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), and Docker or Podman for the database.

```
docker compose up -d              # PostgreSQL 18 on localhost:5433 (with Podman: podman compose up -d)
dotnet run --project src/Erp.Api  # then open http://localhost:5080/swagger
dotnet test                       # all backend tests
```

The API answers in English by default. Send `Accept-Language: tr-TR` for Turkish; Swagger has a field for it.

## Folders

| Path | Contents |
| --- | --- |
| `src` | Backend: `Erp.Api` (host), `Erp.Shared`, and one project per module |
| `tests` | Backend tests: `Erp.UnitTests`, `Erp.IntegrationTests` |
| `docs/backend-plan.md` | Backend design, owners and schedule |
| `database/schema` | Table definitions, one file per module |
| `database/seed` | Sample data |
| `database/tests` | Tests |
| `database/docs/data-dictionary.md` | Every table, column and rule, with diagrams |
| `database/docs/backend-rules.md` | Rules the backend must enforce. Read this before writing backend code. |
| `database/archive` | Older scripts kept for reference. They don't run on this database. |

## Changing the Database

1. Edit the file in `database/schema`, and the sample data if needed.
2. Reinstall on an empty database and run the tests.
3. Update the data dictionary: `PGDATABASE=erp python3 database/docs/tools/gen_data_dictionary.py`

Business rules belong in constraints or the backend, not in new database functions. There are only two: one updates stock balances and the other protects posted records.
