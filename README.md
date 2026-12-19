# ERP-Grad

[![CI](https://github.com/ceksioglu/ERP-Grad/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/ceksioglu/ERP-Grad/actions/workflows/ci.yml)

ERP software for a furniture company, built as our graduation project. It follows the whole business, from buying wood to building a table, selling it and getting paid. Every department works on the same items, people and stock.

| Cycle | What it covers | Owner |
| --- | --- | --- |
| **Order to Cash** (O2C) | Customer orders, shipments, returns, invoices, payments | [gmgunel](https://github.com/gmgunel) |
| **Plan to Manufacture** (P2M) | Bills of materials, production plans, production orders | [ceksioglu](https://github.com/ceksioglu) |
| **Purchase to Pay** (P2P) | Requisitions, purchase orders, deliveries, supplier invoices, payments | [ziyad-21](https://github.com/ziyad-21) |
| **Hire to Retire** (H2R) | Employment, positions, supervisors, salaries | [gmgunel](https://github.com/gmgunel) |

ceksioglu also maintains the shared foundation: the database, sign-in, stock and master data.

[Progress](#progress) · [Architecture](#architecture) · [Run it](#run-it) · [Tests](#tests) · [Contributing](#contributing) · [Documentation](#documentation)

## How the cycles connect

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

## Progress

As of 19 December 2026. The final deadline is 27 December 2026.

| Part | Status | Where |
| --- | --- | --- |
| Database | Done | `main` |
| Shared foundation | Done | `main` |
| Plan to Manufacture | API and reports done. Fixes from an audit in review | `main`, [#83](https://github.com/ceksioglu/ERP-Grad/pull/83) |
| Purchase to Pay | API built, every step from requisition to payment. Three fixes from an audit are needed before it moves to `main` | `cycle/p2p`, [#63](https://github.com/ceksioglu/ERP-Grad/pull/63) |
| Order to Cash | Orders, shipments, invoices, payments and payment reversals, returns, credit notes and refunds done, with a weekly sales report. Shipments can now be prepared as numbered documents and completed by the person assigned. In review: requiring a document for every new shipment. Still to build: shipping serialized items | `cycle/o2c`, [#71](https://github.com/ceksioglu/ERP-Grad/pull/71) |
| Hire to Retire | Hiring, rehiring, assignments, leave and suspension done, with their history and an assignment history report. Still to build: leaving the company, salaries | `cycle/h2r` |
| Frontend | One React app for all cycles. The shell is done: sign-in, menu, English and Turkish, light and dark themes, the shared client and components, and work centres as the example screen. In review: production plans, HR assignments and shipment lookup. The other screens follow | `main`, [#77](https://github.com/ceksioglu/ERP-Grad/pull/77), [#78](https://github.com/ceksioglu/ERP-Grad/pull/78), [#79](https://github.com/ceksioglu/ERP-Grad/pull/79) |

Each cycle is built on its own branch and moves to `main` when it's ready. Plan to Manufacture is there; the other cycles' endpoints are still on their branches. Until Sales and Purchasing arrive, a production plan's calls to them are only logged.

**Next:** the other cycles' APIs move to `main`, and everyone builds their screens until 23 December. From 24 to 26 December we run the whole business through the screens together, fix what we find and remove the demo pages. [docs/frontend-guide.md](docs/frontend-guide.md) has the schedule.

**What works so far**

- **One shared database:** 52 business tables in 8 schemas. Constraints protect the data even if the application has a bug, and posted records can't be changed, only reversed.
- **Sign-in and roles:** Admin, Sales, Purchasing, Production and HR. Each account belongs to an employee, and someone who leaves loses access at once.
- **Stock:** counts, transfers, reversals, stock on a past date and items to reorder. Stock can't go below zero, even when many people post at the same time.
- **Safe retries:** sending the same posting twice, for example after a lost connection, saves it only once.
- **Manufacturing from plan to finished goods:** approving a plan works through every level of the bill of materials and decides what to make and what to buy. Production orders then track materials, operations, receipts and serial numbers.
- **Reports in SQL:** late production orders, weekly production and finished goods received. Each is a SQL file that the API runs as it is, so you can run the same file in psql and compare.
- **One app for every department:** each person sees the screens their role allows, in light or dark.
- **English and Turkish** throughout the API and the app.

## Architecture

```mermaid
flowchart TB
    web["Web app (being built)<br/>React + TypeScript"]
    subgraph api["One ASP.NET Core API, .NET 10"]
        direction LR
        sales[Sales] ~~~ purchasing[Purchasing] ~~~ manufacturing[Manufacturing] ~~~ hr[HR]
        core["Core: sign-in, master data"] ~~~ inventory["Inventory: stock"]
    end
    db[("PostgreSQL 18<br/>one shared database")]
    web -->|HTTP + JSON| api
    api --> db
```

Each cycle is a module with its own database schemas. Modules never use each other directly. They call small shared interfaces, so one request can change several cycles in a single transaction. The reasons behind the design are in [docs/backend-plan.md](docs/backend-plan.md).

## Run it

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), version 10.0.405 or later, and Docker or Podman for the database. On Windows, run the script in Git Bash.

An older SDK can't build the project: 10.0.405 brings the .NET runtime 10.0.16, with December's security fixes. Run `dotnet --version` in the repository: it names the SDK it uses, or says that none is compatible.

```
docker compose up -d                              # PostgreSQL 18 on localhost:5433 (Podman: podman compose up -d)
dotnet run --project src/Erp.Migrator -- --seed   # builds the database, with sample data
scripts/dev-secrets.sh                            # once: stores a token signing key and a password you choose
dotnet run --project src/Erp.Api                  # then open http://localhost:5080/swagger
```

**Sign in from Swagger:** call `POST /api/auth/login` as `admin`, `sales`, `production`, `purchasing` or `hr` with the password you chose. Click **Authorize** and paste the `accessToken`.

**The app:** with the API running, and [Node.js](https://nodejs.org) 22 or later:

```
cd web
npm install
npm run api:types                                 # the API's TypeScript types
npm run dev                                       # then open http://localhost:5173
```

Sign in with the same users and password. [web/README.md](web/README.md) has more.

**See a cycle that isn't on `main` yet:** switch to its branch first, for example `git switch cycle/o2c`, then run the migrator and the API again.

**Good to know**

- Run the migrator again after pulling changes. It only runs the files it hasn't run yet.
- To start over with an empty database, run `docker compose down -v` and then the commands above.
- For another database, give the migrator `--connection "<connection string>"` or set `ERP_DB_CONNECTION`.
- The secrets are kept in `dotnet user-secrets`, outside the repository. Outside Development, set `Jwt__SigningKey` instead.
- The API answers in English. Send `Accept-Language: tr-TR` for Turkish; Swagger has a field for it.

## Tests

```
dotnet test
```

For the app: `npm run check` in `web/`.

Docker must be running: the tests start their own PostgreSQL, so your database isn't touched. They call the real API over HTTP, and each business rule's test is tagged with the rule's number from [backend-rules.md](database/docs/backend-rules.md). CI runs them on every pull request, along with the [database's own tests](database/README.md#test).

## Contributing

1. **Change only your own module.** Need something in a shared part? Ask ceksioglu, and it comes as a separate pull request.
2. **Branch from your cycle's branch** (`cycle/o2c`, `cycle/h2r`, `cycle/p2p` or `cycle/p2m`) and open a small pull request back into it.
3. **Get CI green and one teammate's approval** before merging. Finished work goes from the cycle branch into `main`.

| You're working on | Read |
| --- | --- |
| An API module | [docs/backend-guide.md](docs/backend-guide.md), starting with [section 0](docs/backend-guide.md#0-your-module-and-the-foundation), then the README in your `src/Erp.<Module>` folder |
| A screen | [docs/frontend-guide.md](docs/frontend-guide.md), then [web/README.md](web/README.md) |
| The database | [database/README.md](database/README.md#changing-the-database) |

## Documentation

| Document | What's in it |
| --- | --- |
| [docs/backend-plan.md](docs/backend-plan.md) | Backend design, API conventions, owners and schedule |
| [docs/backend-guide.md](docs/backend-guide.md) | How to build an API module, step by step |
| [docs/frontend-guide.md](docs/frontend-guide.md) | Who builds which screens, and how |
| [database/README.md](database/README.md) | Installing, testing and changing the database |
| [database/docs/backend-rules.md](database/docs/backend-rules.md) | Every business rule the backend enforces |
| [database/docs/data-dictionary.md](database/docs/data-dictionary.md) | Every table, column and constraint, with diagrams |
| [O2C physical ERD](database/docs/o2c-current-erd.md) and [weekly report](database/reports/o2c/README.md) | Current sales relationships and a read-only reporting demo |

| Folder | Contents |
| --- | --- |
| `src` | The API: `Erp.Api` (host), `Erp.Shared`, `Erp.Migrator`, and one project per module |
| `tests` | Unit, architecture and integration tests |
| `web` | The app: the shell, the shared parts and one folder per module |
| `database` | Schema, migrations, sample data and database tests |
| `docs` | Plans and guides |
| `scripts` | `dev-secrets.sh` stores your development secrets, `scaffold.sh` generates a module's entities from the database |

## License

[GPL-3.0](LICENSE)
