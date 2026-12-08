# ERP-Grad backend plan

The database is finished and merged (PR #6). The backend is built on top of it in .NET 10, and is due around **Mon 21 Dec 2026**.

## Who builds what

| Owner | Builds | Project |
|---|---|---|
| ceksioglu | Shared foundation (host, data layer, login, inventory, master data) | `Erp.Api`, `Erp.Shared`, `Erp.Core`, `Erp.Inventory`, `Erp.Migrator` |
| ceksioglu | Plan to Manufacture | `Erp.Manufacturing` |
| gmgunel | Order to Cash, Hire to Retire | `Erp.Sales`, `Erp.HR` |
| ziyad-21 | Purchase to Pay | `Erp.Purchasing` |

You build only your own module. If you need a change in the foundation, ask for it or open a foundation pull request.

## Schedule

| When | What |
|---|---|
| Mon 7 – Thu 10 Dec | Foundation: skeleton and Swagger, migrator, data layer and test setup, login |
| **Thu 10 Dec** | **Kick-off: you start your module** |
| Thu 10 – Fri 11 Dec | Foundation: real stock posting, inventory and master-data endpoints |
| Thu 10 – Fri 18 Dec | Each owner builds their cycle(s) |
| Sat 19 – Mon 21 Dec | Integration: replace fakes, full-cycle test (buy wood → build table → sell → get paid), fixes |

## Architecture

- **One ASP.NET Core app** (a modular monolith). Each module matches database schemas:

| Module | Schemas |
|---|---|
| `Erp.Sales` | `sales` |
| `Erp.Purchasing` | `purchasing` |
| `Erp.HR` | `hr` |
| `Erp.Manufacturing` | `engineering`, `planning`, `production` |
| `Erp.Core` | `core` |
| `Erp.Inventory` | `inventory` |

- **One database, one transaction per request,** shared across modules.
- **No frontend yet.** Try endpoints in **Swagger UI** at `/swagger`.

Module layout (P2M shown; yours looks the same):

```
src/Erp.Manufacturing/
  Controllers/                     thin: routes only, one controller per resource
  Features/<Resource>/<UseCase>/   Request, Handler, Response — the business logic
  Queries/                         read endpoints and reports
  Contracts/                       public interfaces other modules may call
  Data/Generated/                  EF Core entities (generated, don't edit)
  Data/ManufacturingDbContext.cs
  Resources/Messages.resx, Messages.tr.resx
```

## Data access rules

- **EF Core, database-first.** The SQL files in `database/` are the source of truth. Generate your entities with `scripts/scaffold.sh <Module>`. Never edit `Data/Generated/`; put additions in partial classes.
- **Your context writes only your own schemas.** It may read shared tables such as `core.item` and `inventory.stock_balance`. Writing anywhere else is rejected.
- **Stock changes only through `IStockPosting`** from `Erp.Inventory`. Never insert `stock_movement` yourself.
- **Read `database/docs/backend-rules.md` before coding.** Your cycle's rules marked "Backend" are your to-do list.
- **Every write runs through `ICommandRunner`,** which handles the transaction, retries and idempotency.
- **In a handler: lock first, then check, then write.** Lock the parent document with raw SQL (`SELECT … FOR NO KEY UPDATE`), then its lines in id order.
- **Running totals change in SQL** with `ExecuteUpdateAsync(s => s.SetProperty(x => x.Total, x => x.Total + n))`. Never compute the new value in C# and save it.
- **Banned:** `DbContext.Update`, `Attach` and `UpdateRange`. Posted records are never changed; correct them with reversing records.
- **Reads:** `AsNoTracking()`, projected into response objects. Never return entities.
- **Types:**
  - `NUMERIC` → `decimal`. Round with `MidpointRounding.AwayFromZero`, as PostgreSQL does.
  - `DATE` → `DateOnly`, and "today" comes from the injected `TimeProvider`.
  - Status codes → enums stored as strings, matching the database codes exactly.

## Cross-cycle contracts

When your cycle must change another cycle's data, call that module's contract. Until it exists, code against the provided fake.

| Contract | Owner | Used by | Rule |
|---|---|---|---|
| `IStockPosting.Post(batch)` | foundation | everyone | INV-1 … INV-8 |
| `ISalesPlanning.AddPlannedQuantity(orderLineId, qty)` | gmgunel | P2M | MFG-8 |
| `IRequisitionService.CreateForShortages(planId, lines)` | ziyad-21 | P2M | MFG-23 |
| `IItemUnits.MarkShipped(shipmentId, serials)` | ceksioglu | Sales | SAL-16 |
| `IProductionOrderQueries.OpenOrdersFor(employeeId)` | ceksioglu | HR | HR-7 |

## API conventions

- **Controllers, resource URLs.** Use `/api/<resources>` in kebab-case plurals. Actions are sub-resources: `POST /api/production-orders/{id}/release`, `POST /api/sales-orders/{id}/shipments`.
- **Status codes:**

| Code | Used for |
|---|---|
| `200` | Reads, and actions that return the updated document |
| `201` + `Location` | Something created |
| `400` | Invalid input |
| `403` | Not allowed |
| `404` | Not found |
| `409` | Business rule or state conflict |

- **Paging:** `?page=1&pageSize=50` (maximum 200). Responses are `{ items, page, pageSize, total }`.
- **Idempotency.** Every posting request (ship, receive, pay, issue, approve …) requires an `Idempotency-Key: <uuid>` header. A retry with the same key returns the first result and posts nothing new. The foundation handles this; you just mark the endpoint.
- **Errors** are RFC 9457 `ProblemDetails`. The `code` field holds a stable English code (`insufficient_stock`). `title` and `detail` are translated.
- **Language** comes from `Accept-Language`: `en-US` (the default) or `tr-TR`.
  - Add each message to both `Messages.resx` (English) and `Messages.tr.resx` (Turkish).
  - Status codes stay English (`DRAFT`); responses add a translated `statusLabel`.
- **Database errors** map automatically. Register your module's constraint names in the error catalogue, for example `issued_within_required` → 409 `issue_exceeds_requirement`.

## Login and roles

- **Login:** `POST /api/auth/login` returns a JWT. In Swagger, click **Authorize** and paste it.
- **Accounts:** ASP.NET Identity, each user linked to one employee. Development seeds an Admin and one user per role.
- **Roles:** `Admin`, `Sales`, `Purchasing`, `Production`, `HR`.
  - Anyone signed in can read.
  - Writing needs your cycle's role or `Admin`: `[Authorize(Policy = "Write.Sales")]` and so on.
  - Salaries can be read by `HR` and `Admin` only.
- **Who did it:** take the employee from `ICurrentUser.EmployeeId`, never from the request body. Inactive employees are blocked centrally (403 `employee_not_active`).

## Local setup (Docker required)

```
docker compose up -d                              # PostgreSQL 18
dotnet run --project src/Erp.Migrator -- --seed   # schema + sample data + users
dotnet run --project src/Erp.Api                  # then open /swagger
```

To start over: `docker compose down -v`, then run the same commands again.

## Changing the database

1. Never edit `database/schema/01–08`. Add a new file, `database/migrations/NNNN-<what>.sql`, and claim the number in your pull request.
2. Add its `\ir` line to `database/install.sql`.
3. Run the migrator, then `scripts/scaffold.sh` for each affected module.
4. Add database tests if the change adds a rule.

## Testing (xUnit)

- **The bar:** every "Backend" rule of your cycle in `backend-rules.md` has an **HTTP-level integration test** against the real API and PostgreSQL. A database test container starts automatically.
- **Tag each test with its rule:**

  ```
  [Fact, Trait("Rule", "MFG-15")]
  Issue_above_required_quantity_is_rejected()  ->  409 issue_exceeds_requirement
  ```

  Where `backend-rules.md` has a "Must be rejected" name, use it as the test name.
- **Every write test ends with `AssertConsistent()`,** which runs `database/tests/consistency-checks.sql`.
- **Every endpoint that consumes a limited quantity** (stock, ordered quantity, invoice balance) gets a 20-request concurrency test with `ParallelAsync`.
- **Fixture helpers:**

| Helper | Does |
|---|---|
| `LoginAs(Role)` | Returns a client that already carries a JWT |
| `PostWithKey(...)` | Adds an `Idempotency-Key` header |
| `ParallelAsync(n, …)` | Sends many requests at once |
| `AssertProblem(response, status, code)` | Checks an error response |
| `AssertConsistent()` | Runs the database consistency checks |

- **Coverage:** CI reports which of your rules have no test. When your module is finished, add it to `tests/complete-modules.txt`. From then on, a missing rule test fails CI.

## Pull requests

- **Small pull requests,** one feature or a few related rules each.
- **CI must pass:** build, unit, architecture, integration and database tests.
- **One other teammate must approve.** CODEOWNERS requests the module owner automatically. No direct pushes to `main`.
- **No AI attribution lines** in commits or pull request descriptions.

## Further reading

- `database/docs/backend-rules.md`: every rule the backend must enforce.
- `database/docs/data-dictionary.md`: every table, column and constraint.
- `docs/backend-guide.md` (arrives at kick-off): step-by-step how to add a command, a query, a migration and a rule test, with P2M examples.
