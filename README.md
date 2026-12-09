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

A .NET 10 API on top of this database. It's being built now; read [docs/backend-plan.md](docs/backend-plan.md) for the design, owners and schedule, and [docs/backend-guide.md](docs/backend-guide.md) for how to build a module.

### Building your module

Each cycle is one module with one owner: Sales and HR (gmgunel), Purchasing (ziyad-21), Manufacturing and the shared foundation (ceksioglu).

- **Change only your own module:** `src/Erp.<Module>/`, `tests/Erp.IntegrationTests/<Module>/`, and new migrations for your own schemas. The foundation (`Erp.Api`, `Erp.Shared`, `Erp.Core`, `Erp.Inventory`, `Erp.Migrator`), the other modules, the database files, the shared tests and the build settings are shared by everyone. If you need a change there, ask ceksioglu; it comes as a separate foundation pull request.
- **Start with [docs/backend-guide.md, section 0](docs/backend-guide.md#0-your-module-and-the-foundation).** It lists which files are yours, your cycle's branch (`cycle/o2c`, `cycle/h2r`, `cycle/p2p`, `cycle/p2m`) and how pull requests flow from it into `main`, and what to do when you need something outside your module.
- **Then read your module's README** (`src/Erp.Sales/README.md`, `src/Erp.Purchasing/README.md`, `src/Erp.HR/README.md`): the contracts you build and call, and the rules you test.

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), and Docker or Podman for the database.

```
docker compose up -d                              # PostgreSQL 18 on localhost:5433 (with Podman: podman compose up -d)
dotnet run --project src/Erp.Migrator -- --seed   # builds the database, with sample data
scripts/dev-secrets.sh                            # once: stores a token signing key and a password of your choice
dotnet run --project src/Erp.Api                  # then open http://localhost:5080/swagger
dotnet test                                       # all backend tests; Docker must be running
```

To sign in from Swagger, call `POST /api/auth/login` as `admin`, `sales`, `production`, `purchasing` or `hr` with the password you gave `scripts/dev-secrets.sh`, click **Authorize** and paste the `accessToken`. The secrets are kept in `dotnet user-secrets`, outside the repository; outside Development, set `Jwt__SigningKey` instead.

The integration tests start their own PostgreSQL 18 container, so they don't touch your compose database. After a schema change, regenerate the affected module's entities with `scripts/scaffold.sh <Module>` (it runs `dotnet ef` from the repository's tool manifest).

The migrator runs only the files it hasn't run yet, so run it again after pulling changes. Give it `--connection "<connection string>"` (or set `ERP_DB_CONNECTION`) to use another database. To start over: `docker compose down -v`.

### Keeping a database you built with install.sql

The migrator only knows about files it ran itself. On a database built with `database/install.sql` it stops at the first file ("already exists") and changes nothing. To keep your rows, build a new database with the migrator and copy them into it. This works for a database installed from `main` on or after 2026-12-04 (pull request #6), when the schema files took their current shape.

First stop the API and close other connections to the database. The commands use your usual psql settings: add `-h`, `-p` and `-U`, or set `PGHOST`, `PGPORT` and `PGUSER`. Step 3 needs a superuser: `postgres` on your own PostgreSQL, `erp` on the compose one.

```
# 1. Keep the old database under another name
psql -d postgres -c 'ALTER DATABASE erp RENAME TO erp_old'

# 2. Build a new erp, without --seed: your rows replace the sample data
dotnet run --project src/Erp.Migrator -- --connection "Host=localhost;Port=5432;Database=erp;Username=postgres;Password=<password>"

# 3. Empty the new tables and copy your rows in, as they are, in one transaction
{
  echo "SET session_replication_role = replica;"
  psql -d erp -Atc "SELECT 'TRUNCATE ' || string_agg(format('%I.%I', schemaname, tablename), ', ') || ' CASCADE;' FROM pg_tables WHERE schemaname IN ('core', 'inventory', 'hr', 'sales', 'engineering', 'planning', 'production', 'purchasing')"
  pg_dump -d erp_old --data-only -n core -n inventory -n hr -n sales -n engineering -n planning -n production -n purchasing
} | psql -d erp --single-transaction -v ON_ERROR_STOP=1 -q -o /dev/null
```

Step 3 turns triggers off for its own session, so stock balances are copied rather than added up again. That is also why pg_dump's warnings about "circular foreign-key constraints" don't matter here. If step 3 fails, nothing was copied: go back with `dropdb erp` and `psql -d postgres -c 'ALTER DATABASE erp_old RENAME TO erp'`. Once the API works with the new database, `dropdb erp_old`. Don't run the migrator with `--seed` on it later: the sample data would clash with your rows.

The API answers in English by default. Send `Accept-Language: tr-TR` for Turkish; Swagger has a field for it.

## Folders

| Path | Contents |
| --- | --- |
| `src` | Backend: `Erp.Api` (host), `Erp.Shared`, `Erp.Migrator`, and one project per module |
| `tests` | Backend tests: `Erp.UnitTests`, `Erp.ArchitectureTests`, `Erp.IntegrationTests` |
| `scripts/scaffold.sh` | Generates a module's entities from the database |
| `scripts/dev-secrets.sh` | Stores your development secrets (token signing key, development users' password) |
| `docs/backend-plan.md` | Backend design, owners and schedule |
| `docs/backend-guide.md` | How to build a module, step by step |
| `database/schema` | Table definitions, one file per module |
| `database/migrations` | Schema changes made after the first release, one numbered file each |
| `database/seed` | Sample data |
| `database/tests` | Tests |
| `database/docs/data-dictionary.md` | Every table, column and rule, with diagrams |
| [O2C physical ERD](database/docs/o2c-current-erd.md) and [weekly report](database/reports/o2c/README.md) | Current sales relationships and a read-only reporting demo |
| `database/docs/backend-rules.md` | Rules the backend must enforce. Read this before writing backend code. |
| `database/archive` | Older scripts kept for reference. They don't run on this database. |

## Changing the Database

Don't edit the files in `database/schema`: the migrator runs each file only once, so databases that are already built would never get the change.

1. Add a new file, `database/migrations/NNNN-<what>.sql`, and its `\ir` line in `database/install.sql` (see [database/migrations/README.md](database/migrations/README.md)). Update the sample data if needed.
2. Run the migrator, then `scripts/scaffold.sh <Module>` for each module whose tables changed, then the tests above.
3. Update the data dictionary: `PGDATABASE=erp python3 database/docs/tools/gen_data_dictionary.py`

Business rules belong in constraints or the backend, not in new database functions. There are only two: one updates stock balances and the other protects posted records.
