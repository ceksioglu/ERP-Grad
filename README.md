# ERP-Grad

[![CI](https://github.com/ceksioglu/ERP-Grad/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/ceksioglu/ERP-Grad/actions/workflows/ci.yml)

ERP software for a furniture company, built as our graduation project. It follows the whole business, from buying wood to building a table, selling it and getting paid. Every department works on the same items, people and stock.

| Cycle | What it covers | Owner |
| --- | --- | --- |
| **Order to Cash** (O2C) | Customer orders, shipments, returns, invoices, payments | [gmgunel](https://github.com/gmgunel) |
| **Plan to Manufacture** (P2M) | Bills of materials, production plans, production orders | [ceksioglu](https://github.com/ceksioglu) |
| **Purchase to Pay** (P2P) | Requisitions, purchase orders, deliveries, supplier invoices, payments | [ziyad-21](https://github.com/ziyad-21) |
| **Hire to Retire** (H2R) | Hiring, assignments, supervisors, leave, departure, rehiring | [gmgunel](https://github.com/gmgunel) |

ceksioglu also maintains the shared foundation: the database, sign-in, stock and master data.

[Status](#status) · [Architecture](#architecture) · [Run it](#run-it) · [Tests](#tests) · [Contributing](#contributing) · [Documentation](#documentation)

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

## Status

As of 23 December 2026, all four cycles are on `main`, each with its API and its screens. The final deadline is 27 December 2026.

| Part | What's there |
| --- | --- |
| Database | One shared database: 58 business tables in 8 schemas, plus the API's own. Constraints protect the data even if the application has a bug. Posted stock and financial records can't be edited or deleted; where a correction is supported, it's a separate reversing record |
| Shared foundation | Sign-in and roles, user accounts, master data (items, customers, suppliers, departments, locations), stock, and closing a period |
| Order to Cash | Orders, shipments with or without serial numbers, invoices, payments, returns, credit notes, refunds and cancelling, with a weekly sales report |
| Plan to Manufacture | Bills of materials, routings, work centres, production plans, production orders with materials, operations and receipts, and three reports |
| Purchase to Pay | Requisitions, purchase orders, goods receipts, returns, supplier invoices with the three-way match, credit notes, payments and refunds, with a goods receipts report in the app and a weekly purchasing report in SQL |
| Hire to Retire | Hiring, assignments and supervisors, employee details, leave and suspension, departure and rehiring, with their history |

**What it does well**

- **One story from start to end:** a customer order leads to a production plan, the plan asks Purchasing for what's missing, and the finished table is shipped, billed and paid. A test runs this whole story on every change.
- **Sign-in and roles:** Admin, Sales, Purchasing, Production and HR. Each account belongs to an employee. Once someone's departure is saved, their next request is refused, even if they were still signed in.
- **Stock:** counts, transfers, reversals, stock on a past date and items to reorder. Stock can't go below zero, even when many people post at the same time. Each unit of a serial-numbered product can be followed from production to the customer.
- **Safe retries:** when the same user sends a posting again with the same key, as **Retry** does after a lost connection, it's saved only once.
- **Reports in SQL:** the reports on screen have SQL files you can run in psql and compare ([database/reports](database/reports)). The weekly purchasing report is in SQL only.
- **English and Turkish,** light and dark, throughout the app.

**Not in this release**

- Salaries: the table exists, but no part of the app reads or writes it.
- Reversing a posted goods receipt or production receipt. A goods receipt can be corrected with a return to the supplier.
- Four-eyes approval: whoever creates a document may also approve it.

[rule-proposals.md](database/docs/rule-proposals.md) explains why. **Next:** a rehearsal of all four cycles on the final `main`, then the presentation.

## Architecture

```mermaid
flowchart TB
    web["Web app<br/>React + TypeScript"]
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

**Sign in from Swagger:** call `POST /api/auth/login` as `admin`, `sales`, `production`, `purchasing` or `hr` with the password you chose. Click **Authorize** and paste the `accessToken`. Swagger is on in Development; elsewhere only if `Swagger:Enabled` is set.

**The app:** with the API running, and [Node.js](https://nodejs.org) 22 or later:

```
cd web
npm install
npm run api:types                                 # the API's TypeScript types
npm run dev                                       # then open http://localhost:5173
```

Sign in with the same users and password. [web/README.md](web/README.md) has more.

To serve the app from the API instead, as in a presentation, run `npm run build` in `web/` and open http://localhost:5080.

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
2. **Branch from `main`,** named after your cycle and the change (`o2c/…`, `h2r/…`, `p2p/…`, `p2m/…`), and open a small pull request back into `main`. The old `cycle/…` branches are fully merged and no longer used.
3. **Get CI green and one teammate's approval** before merging.

| You're working on | Read |
| --- | --- |
| An API module | [docs/backend-guide.md](docs/backend-guide.md), starting with [section 0](docs/backend-guide.md#0-your-module-and-the-foundation), then the README in your `src/Erp.<Module>` folder |
| A screen | [docs/frontend-guide.md](docs/frontend-guide.md), then [web/README.md](web/README.md) |
| The database | [database/README.md](database/README.md#changing-the-database) |

## Documentation

| Document | What's in it |
| --- | --- |
| [docs/backend-plan.md](docs/backend-plan.md) | Backend design, API conventions and owners |
| [docs/backend-guide.md](docs/backend-guide.md) | How to build an API module, step by step |
| [docs/frontend-guide.md](docs/frontend-guide.md) | Every screen, its owner, and how to build one |
| [web/README.md](web/README.md) | Running the app, its folders and shared components |
| [database/README.md](database/README.md) | Installing, testing and changing the database |
| [database/docs/backend-rules.md](database/docs/backend-rules.md) | Every business rule, and what enforces it |
| [database/docs/rule-proposals.md](database/docs/rule-proposals.md) | Rule changes the team discussed, and what was decided |
| [database/docs/data-dictionary.md](database/docs/data-dictionary.md) | Every table, column and constraint, with diagrams |
| ERDs: [O2C](database/docs/o2c-current-erd.md), [P2M](database/docs/p2m-current-erd.md) | The tables of a cycle and how they connect. The [P2P dictionary](database/docs/p2p-data-dictionary.md) has its own diagram and status flows |
| Reports: [O2C](database/reports/o2c/README.md), [P2M](database/reports/p2m/README.md), [P2P](database/reports/p2p/README.md) | The SQL reports, how to run them in psql and what they show |
| Modules: [Sales](src/Erp.Sales/README.md), [Manufacturing](src/Erp.Manufacturing/README.md), [Purchasing](src/Erp.Purchasing/README.md), [HR](src/Erp.HR/README.md) | Each module's endpoints, rules and contracts |

| Folder | Contents |
| --- | --- |
| `src` | The API: `Erp.Api` (host), `Erp.Shared`, `Erp.Migrator`, and one project per module |
| `tests` | Unit, architecture and integration tests |
| `web` | The app: the shell, the shared parts and one folder per module |
| `database` | Schema, migrations, sample data and database tests |
| `docs` | Design and guides |
| `scripts` | `dev-secrets.sh` stores your development secrets, `scaffold.sh` generates a module's entities from the database |

## License

[GPL-3.0](LICENSE)
