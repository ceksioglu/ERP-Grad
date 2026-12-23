# Purchase to Pay: rehearsal script

One build, one database, the whole cycle on the React screens: requisition, order, goods receipt, invoice, return, credit note, payment. The new goods receipt is then found by its ID in the SQL report, on the screen and in psql. It takes about ten minutes.

## Before the rehearsal (once)

```sh
docker compose up -d                                  # PostgreSQL 18 on localhost:5433
dotnet run --project src/Erp.Migrator -- --seed       # schema + sample data (run again after pulling)
scripts/dev-secrets.sh                                # once: the development users' password
(cd web && npm ci && npm run api:types && npm run build)   # the app, served by the API
dotnet run --project src/Erp.Api                      # http://localhost:5080
```

Check that it's up: `http://localhost:5080/purchasing` shows the sign-in page. Sign in as `purchasing`.

## The demo

| # | Say | Do | They see |
|---|---|---|---|
| 1 | "A department needs 10 boards." | **Requisitions**, **New requisition**: department `STN`, item `HM-0002`, quantity 10. Save, submit, approve | The requisition goes from draft to approved |
| 2 | "Purchasing orders them." | On the requisition, pick supplier Anadolu Levha (`T-0002`) and **Create purchase order**. Approve it and mark it as sent | The order at the list price, 1,200 TRY; the requisition is closed |
| 3 | "8 pass inspection, 2 are scratched." | On the order, **Receive goods**: location `DEPO-ANA`, delivery note `IRS-DEMO-001`, accepted **8**, rejected **2**, reason `Scratched surface` | The receipt ID and its stock movement |
| 4 | "The same record in the SQL report." | Scroll to **The same receipt in the SQL report**, then run the psql command below | Accepted 8, rejected 2, posted to stock 8, the same movement |
| 5 | "The supplier bills the 8 we kept." | On the order, **Record invoice**, quantity 8 | Total 11,520.00 TRY with 20% VAT; every line matches |
| 6 | "The order, the receipt and the invoice agree." | **Approve** the invoice | It can be paid |
| 7 | "One board turns out to be faulty." | On the receipt, return **1**, reason `Cracked` | Stock falls by 1; the return isn't credited yet |
| 8 | "The supplier credits it." | On the invoice, **Record a credit note**: 1,200 net, 240 VAT, tick the return | Balance due 10,080.00 TRY; the return is credited |
| 9 | "Only then is the rest paid." | **Pay** the balance | Balance due 0 |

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
- **The page is Swagger, or a 404:** the app isn't built. Run the `web` line above and restart the API.
- **A save gets no answer:** use the retry the screen offers. It sends the same request with the same key, so it's saved only once.
- **Fresh start:** `docker compose down -v`, then `docker compose up -d` and run the migrator again.

The weekly overview for the same week is `database/reports/p2p/weekly_purchasing.sql` (see its README).
