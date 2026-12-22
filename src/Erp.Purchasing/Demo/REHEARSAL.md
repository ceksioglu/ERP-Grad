# Purchase to Pay: rehearsal script

One build, one database. A new goods receipt is entered on the screen and then found, by its ID, in the SQL report, both on the screen and in psql. It takes about five minutes.

## Before the rehearsal (once)

```sh
docker compose up -d                                  # PostgreSQL 18 on localhost:5433
dotnet run --project src/Erp.Migrator -- --seed       # schema + sample data (run again after pulling)
scripts/dev-secrets.sh                                # once: the development users' password
dotnet run --project src/Erp.Api                      # Development: http://localhost:5080
```

Check that it's up: `http://localhost:5080/swagger` opens, and `http://localhost:5080/purchasing/goods-receipts` shows the sign-in panel.

The sample data has one open order, **PO-2026-0005** (status Sent). To show a fresh order instead, create and approve one in Swagger as `purchasing`. Create it with `POST /api/purchase-orders` and `{"supplierId": 2, "expectedOn": "<a day after today>", "lines": [{"itemId": 2, "quantity": 10}]}`, then send `POST /api/purchase-orders/{id}/approve` with an `Idempotency-Key`.

## The demo

| # | Say | Do | They see |
|---|---|---|---|
| 1 | "Goods arrive from the supplier with a delivery note." | Open `/purchasing/goods-receipts` and sign in as `purchasing` | The receipt form and the report below it |
| 2 | "We receive against an approved order only." | Pick the order; pick location `DEPO-ANA` | Its lines with ordered, received so far and open |
| 3 | "Inspection: 8 pass, 2 are scratched." | Delivery note `IRS-DEMO-001`; accepted **8**, rejected **2**, reason `Scratched surface`; **Post goods receipt** | "Receipt ID N · GR-2026-000N", the stock movement number, and the psql command |
| 4 | "The same record in the SQL report." | Nothing: the report runs by itself, filtered to that ID | The row highlighted: accepted 8, rejected 2, stock posted 8, the movement number |
| 5 | "And straight from the database." | Run the psql command shown on the screen (below) | The same receipt line, same numbers |
| 6 | "Rejected goods never enter stock; a retry never posts twice." | Optional: in Swagger, `GET /api/stock/movements/{movement number}` | A RECEIPT movement of 8, not 10 |

psql, from the repository folder (password `erp_local`):

```sh
PGOPTIONS='-c default_transaction_read_only=on' psql -h 127.0.0.1 -p 5433 -U erp -d erp -X -x \
  -v from= -v to= -v receipt_id=<N> -f database/reports/p2p/goods-receipts.sql
```

Without psql on the laptop, use the container's:

```sh
docker compose exec -T db psql -U erp -d erp -X -x -v from= -v to= -v receipt_id=<N> < database/reports/p2p/goods-receipts.sql
```

## If something goes wrong

- **Sign-in says the password is wrong:** run `scripts/dev-secrets.sh` again and restart the API.
- **No orders in the list:** every open order is fully received. Create and approve one, as described above.
- **"No answer from the server":** press **Retry the same receipt**. It sends the same receipt with the same key, so it's posted only once.
- **Fresh start:** `docker compose down -v`, then `docker compose up -d` and run the migrator again.

The weekly overview for the same week is `database/reports/p2p/weekly_purchasing.sql` (see its README).
