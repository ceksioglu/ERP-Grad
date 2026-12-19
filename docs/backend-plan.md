# ERP-Grad backend plan

The database is finished and merged (PR #6). The backend is built on top of it in .NET 10, and is due around **Mon 21 Dec 2026**.

## Who builds what

| Owner | Builds | Project |
|---|---|---|
| ceksioglu | Shared foundation (host, data layer, login, inventory, master data) | `Erp.Api`, `Erp.Shared`, `Erp.Core`, `Erp.Inventory`, `Erp.Migrator` |
| ceksioglu | Plan to Manufacture | `Erp.Manufacturing` |
| gmgunel | Order to Cash, Hire to Retire | `Erp.Sales`, `Erp.HR` |
| ziyad-21 | Purchase to Pay | `Erp.Purchasing` |

**You change only your own module:** its project folder, its folder under `tests/Erp.IntegrationTests/`, and new migrations for its own schemas. The foundation, the other modules, the database files, the shared tests and the build settings aren't yours to change. If you need something there, ask ceksioglu, and it comes as a small foundation pull request. [backend-guide.md, section 0](backend-guide.md#0-your-module-and-the-foundation) lists exactly which files are yours, which branch to start from, and what to do for each kind of need.

## Schedule

| When | What |
|---|---|
| Mon 7 – Tue 8 Dec | Foundation: skeleton and Swagger, migrator, data layer and test setup, login, contracts, stock posting, inventory and master-data endpoints (pull requests #15 to #23, merged 8 Dec) |
| **Tue 8 Dec** | **Kick-off: you start your module on your cycle branch** ([backend-guide.md](backend-guide.md), section 0) |
| Tue 8 – Fri 18 Dec | Each owner builds their cycle(s); ceksioglu builds P2M |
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
- **The frontend is one React app** for all cycles, in `web/`; [frontend-guide.md](frontend-guide.md) says who builds what. Try endpoints in **Swagger UI** at `/swagger`.

Module layout (P2M shown; yours looks the same):

```
src/Erp.Manufacturing/
  Controllers/                     thin: routes only, one controller per resource
  Features/<Resource>/             commands with their handlers (the business logic), and <Resource>Queries for reads
  Data/tables.txt                  the schemas and tables your context maps, for scripts/scaffold.sh
  Data/Generated/                  EF Core entities and context (generated, don't edit)
  Data/ManufacturingDbContext.cs   your partial additions to the generated context
  Errors/ManufacturingErrors.cs    your error codes, and which constraint becomes which error
  Resources/Messages.resx, Messages.tr.resx
```

Contracts that other modules call live in `src/Erp.Shared/Contracts/<Module>/`, not in your module (see below).

## Data access rules

- **EF Core, database-first.** The SQL files in `database/` are the source of truth. List your schemas and read-only tables in `Data/tables.txt`, then generate with `scripts/scaffold.sh <Module>`. Never edit `Data/Generated/`; put additions in partial classes. CI re-generates every module and fails if the result differs from what's committed.
- **Register your context in your module's `AddServices`:** `services.AddModuleDbContext<SalesDbContext>(new ModuleTables(OwnedSchemas: ["sales"], InsertOnly: [...]))`. It then shares the request's connection and transaction.
- **Your context writes only your own schemas.** It may read shared tables such as `core.item` and `inventory.stock_balance`. Saving changes anywhere else, or changing a row of an `InsertOnly` table, throws before any SQL runs. (`ExecuteUpdateAsync` isn't checked; the database still blocks changes to posted records.)
- **Stock changes only through `IStockPosting`** (`Erp.Shared/Contracts/Inventory`). Never insert `stock_movement` yourself. It checks dates (CORE-7, INV-5), whole quantities (CORE-6) and active locations, and before the command commits, that every movement has its document (INV-2).
- **Read `database/docs/backend-rules.md` before coding.** Your cycle's rules marked "Backend" are your to-do list.
- **Every write runs through `ICommandRunner`,** which handles the transaction, retries and idempotency.
- **In a handler: lock first, then check, then write.** Lock the parent document with raw SQL (`SELECT … FOR NO KEY UPDATE`), then its lines in id order.
- **Running totals change in SQL** with `ExecuteUpdateAsync(s => s.SetProperty(x => x.Total, x => x.Total + n))`. Never compute the new value in C# and save it.
- **Banned, as build errors (RS0030, with the reason in your IDE):** `DbContext.Update`, `Attach`, `UpdateRange` and the `DbSet` versions; starting or committing a transaction (the command runner does it); `DateTime.Now`, `Today`, `UtcNow` and `DateTimeOffset.Now` (inject `TimeProvider`). The list is `src/BannedSymbols.txt`. Posted records are never changed; correct them with reversing records.
- **Reads:** `AsNoTracking()`, projected into response objects. Never return entities.
- **Types:**
  - `NUMERIC` → `decimal`. Round with `MidpointRounding.AwayFromZero`, as PostgreSQL does.
  - `DATE` → `DateOnly`, and "today" comes from the injected `TimeProvider`.
  - `TIMESTAMPTZ` → `DateTime` in UTC (the generator's choice).
  - Status codes → enums stored as strings, matching the database codes exactly.

## Cross-cycle contracts

When your cycle must change another cycle's data, call that module's contract. Until its owner registers the real one, a stand-in takes its place: it changes nothing, records the call and logs a warning (see [backend-guide.md](backend-guide.md#7-contracts-with-other-cycles)).

Every contract interface lives in `src/Erp.Shared/Contracts/<OwningModule>/`, and the owning module implements and registers it. Modules never reference each other: P2M calls Sales (`ISalesPlanning`) and Sales calls P2M (`IItemUnits`), and two projects can't reference each other. An architecture test fails if one module uses another directly.

| Contract | Owner | Used by | Rule |
|---|---|---|---|
| `IStockPosting.PostAsync(movements)`, `ReverseAsync(movementId, reason)` | foundation | everyone | INV-1 … INV-8 |
| `IAdminAccounts.EnsureEmployeeCanLeaveAsync(employeeId)` | foundation | HR | CORE-9 |
| `IEmployees.CreateAsync / UpdateAsync / DeactivateAsync / ReactivateAsync` | foundation | HR | CORE-2, CORE-9, CORE-10 |
| `ISalesPlanning.AddPlannedQuantityAsync(orderLineId, quantity)` | gmgunel | P2M | MFG-8 |
| `IRequisitionService.CreateForShortagesAsync(planId, lines, requiredBy)` | ziyad-21 | P2M | MFG-23 |
| `IItemUnits.MarkShippedAsync(shipmentId, itemId, serialNumbers)` | ceksioglu | Sales | SAL-16 |
| `IProductionOrderQueries.OpenOrdersForAsync(employeeId)` | ceksioglu | HR | HR-7 |

## API conventions

- **Controllers, resource URLs.** Use `/api/<resources>` in kebab-case plurals. Actions are sub-resources: `POST /api/production-orders/{id}/release`, `POST /api/sales-orders/{id}/shipment-documents`.
- **Status codes:**

| Code | Used for |
|---|---|
| `200` | Reads, and actions that return the updated document |
| `201` + `Location` | Something created |
| `400` | Invalid input |
| `403` | Not allowed |
| `404` | Not found |
| `409` | Business rule or state conflict |

- **Paging:** `?page=1&pageSize=50` (maximum 200). Responses are `{ items, page, pageSize, total }`. Take `[FromQuery] PageRequest paging`, order the query, and return `await query.ToPageAsync(paging, cancellationToken)` (a `Paged<T>`).
- **Idempotency.** Mark every posting action, one that changes stock, money, a running total or a document's status (ship, receive, pay, issue, approve …), with `[RequiresIdempotencyKey]`. It then needs an `Idempotency-Key: <uuid>` header (400 `idempotency_key_required` without one). Other writes, such as creating a draft, may send one too. A retry with the same key and the same request returns the first response, with `Idempotent-Replayed: true`, and posts nothing new. The same key with a different request, or from another user, gets 409 `idempotency_key_conflict`. The command runner does all of it.
- **Commands.** A command is a record implementing `ICommand<TResponse>` (or `ICreateCommand<TResponse>` when it creates a document). Its `ICommandHandler<TCommand, TResponse>` is found by `services.AddCommandHandlers(assembly)`. The controller calls `await commands.ExecuteAsync(command, cancellationToken)`.
- **Errors** are RFC 9457 `ProblemDetails`. The `code` field holds a stable English code (`insufficient_stock`). `title` holds the message, translated.
- **Business rule failures:** declare the error in your errors class, `public static readonly ErpError IssueExceedsRequirement = Error("issue_exceeds_requirement", 409)`, add its text to both message files with the code as the key, and `throw new ErpException(ManufacturingErrors.IssueExceedsRequirement, args)` in the handler. Everything the command wrote is rolled back.
- **Validation:** DataAnnotations (`[Required]`, `[Range]` …) on the request. The 400 messages are translated automatically, and keyed by the JSON name (`lines[0].quantity`).
- **Language** comes from `Accept-Language`: `en-US` (the default) or `tr-TR`.
  - Add each message to both `Messages.resx` (English) and `Messages.tr.resx` (Turkish).
  - Status codes stay English (`DRAFT`); responses add a translated `statusLabel`. Reference codes (units, item categories, movement and location types) come with a label too, from `Erp.Shared.Resources.Labels`.
- **Database errors** map automatically. List your constraints in your errors class's `Constraints`, keyed `schema.constraint_name` (names repeat across schemas: `sales.paid_within_total`, `purchasing.paid_within_total`), for example `production.issued_within_required` → 409 `issue_exceeds_requirement`. A constraint a request can't break goes in `Unmapped`, with the reason. Register with `services.AddConstraintErrors(ManufacturingErrors.Constraints)`. Unlisted constraints get a generic code and a warning in the log.

## Login and roles

- **Login:** `POST /api/auth/login { userName, password }` returns `{ accessToken, tokenType, expiresAt }`, a JWT valid for 8 hours. In Swagger, click **Authorize** and paste the `accessToken`. `GET /api/auth/me` shows who you are.
- **Development users:** `admin`, `sales`, `production`, `purchasing` and `hr`, one per role, linked to the sample employees E-0001, E-0002, E-0003, E-0004 and E-0006. The API creates them at startup in Development, with the password you chose in `scripts/dev-secrets.sh`.
- **Accounts:** ASP.NET Identity in the `auth` schema, each account linked to one employee. Admins manage them under `/api/users` (create, roles, reset password, lock, unlock).
- **Roles:** `Admin`, `Sales`, `Purchasing`, `Production`, `HR` (`ErpRoles`).
  - Anyone signed in can read. Every endpoint needs a signed-in user unless it says `[AllowAnonymous]`.
  - Writing needs your cycle's role or `Admin`: put `[Authorize(Policy = ErpPolicies.WriteSales)]` (or `WritePurchasing`, `WriteManufacturing`, `WriteHR`) on every writing action. An architecture test fails if a POST, PUT, PATCH or DELETE action doesn't say who may call it.
  - Stock counts, transfers between locations and their reversals: `Admin`, `Production` and `Purchasing` (`ErpPolicies.WriteInventory`), the people who run the warehouse.
  - Master data: `Sales` and `Admin` manage customers, `Purchasing` and `Admin` suppliers; items, departments and stock locations are `Admin`'s. Customers, suppliers and employees get the next number (M-0001, T-0001, E-0001); item, department and location codes are typed. Nothing is deleted: `POST …/{id}/deactivate` and `/activate`.
  - Salaries can be read by `HR` and `Admin` only: `ErpPolicies.ReadSalaries`.
- **Who did it:** take the employee from `ICurrentUser.EmployeeId`, never from the request body.
- **Inactive employees** (inactive, on leave, suspended, gone, or not started yet) can't sign in, and the command runner refuses their writes with 403 `employee_not_active` (CORE-2, HR-9). You don't check this yourself.
- **Changes take effect at once:** locking an account, resetting its password or changing its roles ends the tokens it already has.
- **Requests that contain a password** are marked `[NoIdempotencyKey]`: the command runner would store a hash of the request with the key.

## Local setup (Docker required)

```
docker compose up -d                              # PostgreSQL 18
dotnet run --project src/Erp.Migrator -- --seed   # schema + sample data
scripts/dev-secrets.sh                            # once: your token signing key and the development users' password
dotnet run --project src/Erp.Api                  # creates the development users; then open /swagger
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
| `class MyTests(ErpApi api) : IClassFixture<ErpApi>` | The real API on your test class's own copy of the sample database |
| `api.LoginAs(ErpRoles.Production)` | A client signed in as that role's development user (real login) |
| `api.Anonymous()` | A client that isn't signed in |
| `api.CreateUserAsync(roles…)` | A new employee with an account; returns the account and a client signed in as it |
| `api.CreateEmployeeAsync(…)` | A new employee, active or not, for tests about employee status |
| `client.PostWithKeyAsync(url, body)` | Adds an `Idempotency-Key` header |
| `Http.ParallelAsync(n, …)` | Sends many requests at once |
| `response.AssertProblemAsync(status, code)` | Checks an error response |
| `api.QueryAsync<T>(sql, …)` | Reads a value from your class's database |
| `api.ExecuteAsync(sql, …)` | Changes your class's database behind the API's back |
| `api.AssertConsistentAsync()` | Runs the database consistency checks |

- **Coverage:** every CI run's summary shows, per module, which "Backend" rules have no tagged test yet. When your module is finished, add it to `tests/complete-modules.txt`. From then on, CI fails if one of your rules has no tagged test, or a constraint in your schemas has no error in your catalogue.

## Pull requests

- **Small pull requests,** one feature or a few related rules each, changing only your module's files, into your cycle branch (`cycle/o2c`, `cycle/h2r`, `cycle/p2p`, `cycle/p2m`). Each cycle branch goes into `main` through one pull request per finished slice, at the latest before integration.
- **CI must pass:** build, unit, architecture, integration and database tests.
- **One other teammate must approve.** CODEOWNERS requests the module owner automatically. No direct pushes to `main`.
- **No AI attribution lines** in commits or pull request descriptions.

## Further reading

- `database/docs/backend-rules.md`: every rule the backend must enforce.
- `database/docs/data-dictionary.md`: every table, column and constraint.
- [docs/backend-guide.md](backend-guide.md): what's yours to change, then step by step how to add a command, an endpoint, a query, a contract, a migration and a rule test, with a P2M example.
- `src/Erp.<Module>/README.md`: your module's contracts and rules.
- [docs/frontend-guide.md](frontend-guide.md): the screens, their owners and how to build one.
