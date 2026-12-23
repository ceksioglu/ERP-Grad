# Database

PostgreSQL 18, with one schema or more per cycle and two that everyone shares.

| Schemas | Contents |
| --- | --- |
| `core` | Shared: items, customers, suppliers, employees, departments |
| `inventory` | Shared: stock locations, balances and movements |
| `sales` | Order to Cash |
| `engineering`, `planning`, `production` | Plan to Manufacture |
| `purchasing` | Purchase to Pay |
| `hr` | Hire to Retire |
| `api`, `auth` | The backend's own tables: idempotency keys and accounts |

To work on the backend, you don't need to install anything here: the migrator builds the database for you ([Run it](../README.md#run-it)).

## Install without the backend

You need PostgreSQL with the `btree_gist` extension. The Windows and Mac installers include it. On Linux it may be in the `postgresql-contrib` package. Tested on PostgreSQL 18. Run these from the repository's main folder:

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

## Changing the database

Don't edit the files in `database/schema`: the migrator runs each file only once, so databases that are already built would never get the change.

1. Add a new file, `database/migrations/NNNN-<what>.sql`, and its `\ir` line in `database/install.sql` (see [migrations/README.md](migrations/README.md)). Update the sample data if needed.
2. Run the migrator, then `scripts/scaffold.sh <Module>` for each module whose tables changed, then the tests above.
3. Update the generated documents: `PGDATABASE=erp python3 database/docs/tools/gen_data_dictionary.py` writes the data dictionary and the P2M ERD. After a change to `purchasing`, or to a Purchase to Pay rule or test, run `gen_p2p_data_dictionary.py` too.

Business rules belong in constraints or the backend, not in new database functions. There are only three: `inventory.update_stock_balance` keeps the stock balances, `core.block_change` protects posted records, and `purchasing.credit_note_supplier` copies the invoice's supplier onto a credit note, so its number can be unique per supplier.

## Keeping a database you built with install.sql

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

## Folders

| Path | Contents |
| --- | --- |
| `schema` | Table definitions, one file per module |
| `migrations` | Schema changes made after the first release, one numbered file each |
| `seed` | Sample data |
| `tests` | Database tests |
| `checks` | Read-only checks to run before upgrading a database that already has records |
| `reports` | SQL reports per cycle, for psql and the API |
| `docs/data-dictionary.md` | Every table, column and rule, with diagrams |
| `docs/backend-rules.md` | Every business rule, and what enforces it. Read this before writing backend code. |
| `docs/rule-proposals.md` | Rule changes the team discussed, and what was decided |
| `archive` | Older scripts kept for reference. They don't run on this database. |
