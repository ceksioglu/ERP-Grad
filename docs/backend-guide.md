# Backend guide

How to build your cycle's module, step by step. [backend-plan.md](backend-plan.md) has the conventions and the reasons behind them; this guide shows the code. The example is P2M's material issue (MFG-14, MFG-15), because it uses most of the foundation: a lock, a running total, a stock movement through a contract, idempotency and a rule test.

Before you start, read your cycle's section of [database/docs/backend-rules.md](../database/docs/backend-rules.md). Every rule marked "Backend" there needs a tagged test.

## 0. Your module and the foundation

Three people build on one foundation at the same time. To keep it working for everyone, **you change only your own module.** The foundation (the host, data layer, sign-in, stock, master data, test setup and CI) is maintained by ceksioglu. Every cycle runs on it, so a change there can break the other modules, sometimes in ways CI doesn't catch. Everything you need is already there, and section 7 explains how to reach the other cycles.

**Yours: change freely**

| Path | What |
|---|---|
| `src/Erp.<YourModule>/` | Everything in it: `<Module>Module.cs`, controllers, features, errors, messages, `Data/tables.txt`, the generated entities and your partial classes |
| `tests/Erp.IntegrationTests/<YourModule>/` | Your tests, your test data helpers, and test-only endpoints if you need them (route them under `test/<module>/`) |
| `database/migrations/NNNN-<what>.sql` | New files only, changing only your own schemas, plus their `\ir` line in `database/install.sql`. Claim the number in your pull request. |
| `database/docs/data-dictionary.md` | The entries for the tables your migration changes |
| `database/reports/<cycle>/` | Your reports: the SQL files that psql and your API run |
| `database/docs/<cycle>-*` | Your cycle's models and data dictionary, and the scripts that draw them (`database/docs/tools/gen_<cycle>_*`) |
| `tests/complete-modules.txt` | Your module's line, in your final pull request |
| `web/src/modules/<yourmodule>/` | Your screens ([frontend-guide.md](frontend-guide.md)) |

**Not yours: don't change**

| Path | Why |
|---|---|
| `src/Erp.Api`, `src/Erp.Shared` (contracts included), `src/Erp.Core`, `src/Erp.Inventory`, `src/Erp.Migrator` | The foundation every module runs on |
| The other cycles' modules (`Erp.Sales`, `Erp.Purchasing`, `Erp.HR`, `Erp.Manufacturing`) | Their owner's. Reach them through contracts; an architecture test fails if one module uses another directly. |
| `database/schema/`, `database/seed/`, migrations already on `main`, `database/tests/`, `database/docs/backend-rules.md` | Databases that are already built never see edits to these, and every cycle shares them |
| `tests/Erp.IntegrationTests/Infrastructure`, `Foundation`, `Core`, `Inventory`; `tests/Erp.UnitTests`, `tests/Erp.ArchitectureTests`, `tests/Shared` | The shared test setup and the foundation's own tests |
| `Directory.Build.props`, `Directory.Packages.props`, `src/BannedSymbols.txt`, `ERP-Grad.slnx`, `global.json`, `.editorconfig`, `.github/`, `scripts/`, `docker-compose.yml`, `docs/` | Build, CI and tooling settings, and these documents |

**When you need something outside your module**

| You need | Do this |
|---|---|
| To read a shared table (`core.item`, `core.customer`, `inventory.stock_balance`, …) | Add `table core.customer` to your `Data/tables.txt` and run `scripts/scaffold.sh <Module>`. Your context can read it; the write guard stops it writing. |
| To change stock | `IStockPosting` (section 4) |
| To check a posting date or a whole quantity | `IPostingRules` (section 4) |
| To change another cycle's data | That cycle's contract (section 7). Until its owner builds it, the stand-in records your call. |
| To create or retire an employee (HR) | `IEmployees` (section 7) |
| A new table or column in your own schemas | A migration in your pull request (section 8) |
| A new contract or a change to one, a new policy or role, a change to a core or inventory table, a NuGet package, a test helper everyone could use, or a fix to a foundation bug | Ask ceksioglu: a message, or a GitHub issue that says what you need and why. It comes as a small foundation pull request. Meanwhile keep building against what exists, such as the stand-in. |

Don't change a foundation file in your branch "for now". The change hides inside your module's pull request, and the next foundation update conflicts with it. If a test fails because of the foundation, report it with the request that fails.

**Your branch.** Each cycle has its own branch, made from `main`:

| Branch | Cycle | Owner |
|---|---|---|
| `cycle/o2c` | Order to Cash (`Erp.Sales`) | gmgunel |
| `cycle/h2r` | Hire to Retire (`Erp.HR`) | gmgunel |
| `cycle/p2p` | Purchase to Pay (`Erp.Purchasing`) | ziyad-21 |
| `cycle/p2m` | Plan to Manufacture (`Erp.Manufacturing`) | ceksioglu |

Branch each feature from your cycle branch and open a small pull request into it. CI runs, and your module's second reviewer approves:

```
git fetch origin
git switch -c o2c/shipments origin/cycle/o2c   # <cycle>/<feature>
# ... commit your work ...
git push -u origin o2c/shipments
gh pr create --base cycle/o2c
```

When a slice of your cycle is finished, and at the latest before integration on 19 December, open one pull request from your cycle branch into `main`.

**Foundation updates arrive on `main`.** To pick them up, merge `main` into your cycle branch: `git switch cycle/o2c && git merge origin/main && git push`. `main` holds only reviewed work, so this needs no pull request of its own. Merge, don't rebase: others branch from your cycle branch. If your work started from an old foundation branch (`backend/f4a-auth`, `backend/f4b-contracts`, `backend/f5b-core`), merge `origin/cycle/<yours>` into it and point its pull request at your cycle branch. One change affects callers of `IStockPosting`: reversals go through `ReverseAsync`, and `StockMovementRequest` no longer has `ReversesMovementId`.

**Your pull requests** change only the paths under "Yours" above. A pull request that changes a foundation file goes back for that part to be split out, even if CI passes. `.github/CODEOWNERS` asks the reviewers automatically: your module's second reviewer for your module's files, your cycle's reports and docs in `database/` included, and for any shared file ceksioglu, with gmgunel as the foundation's second reviewer. Shared files include a new migration, the data dictionary and `tests/complete-modules.txt`. It only asks: nothing on GitHub enforces the approval, so wait for it before you merge.

## 1. Generate your entities

List the tables your context maps in `src/Erp.<Module>/Data/tables.txt`: your own schemas, plus any shared tables you read (such as `core.item`). Then run:

```
scripts/scaffold.sh Manufacturing
```

It writes `Data/Generated/`. Never edit those files: CI generates them again and fails if they differ. Put additions in a partial class next to them, such as `Data/ManufacturingDbContext.cs`.

## 2. Register your module

Everything goes in your module's `AddServices`:

```csharp
public void AddServices(IServiceCollection services, IConfiguration configuration)
{
    services.AddModuleDbContext<ManufacturingDbContext>(new ModuleTables(
        OwnedSchemas: ["engineering", "planning", "production"],
        InsertOnly: ["production.material_movement", "production.production_receipt"])); // posted rows are final
    services.AddConstraintErrors(ManufacturingErrors.Constraints);
    services.AddCommandHandlers(typeof(ManufacturingModule).Assembly);
    services.AddQueries(typeof(ManufacturingModule).Assembly);
    services.AddScoped<IItemUnits, ItemUnits>(); // a contract you own: the real one replaces the stand-in
}
```

`AddCommandHandlers` finds every `ICommandHandler`, and `AddQueries` every class whose name ends in `Queries`. If you registered a query class by hand (`services.AddScoped<OrderQueries>()`), `AddQueries` now does it for you.

## 3. Errors and their texts

One class per module, `Errors/ManufacturingErrors.cs`. Each error has a stable English code and an HTTP status:

```csharp
public static class ManufacturingErrors
{
    private static ErpError Error(string code, int status) => new(code, status, typeof(Messages));

    public static readonly ErpError OrderNotFound = Error("production_order_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError OrderNotReleased = Error("order_not_released", StatusCodes.Status409Conflict);
    public static readonly ErpError IssueExceedsRequirement = Error("issue_exceeds_requirement", StatusCodes.Status409Conflict);

    /// <summary>The error each constraint turns into (backend-rules.md rule 6).</summary>
    public static readonly ConstraintErrors Constraints = new(
        new Dictionary<string, ErpError>
        {
            ["production.issued_within_required"] = IssueExceedsRequirement,
        },
        Unmapped:
        [
            "production.material_movement_movement_type_check", // always the column default or PROD_RETURN, set by the backend
        ]);
}
```

Add each code's text to `Resources/Messages.resx` (English) and `Resources/Messages.tr.resx` (Turkish), with the code as the key. `{0}`, `{1}` … are the arguments you pass to `ErpException`:

```xml
<data name="order_not_released" xml:space="preserve"><value>Production order {0} isn't released, so no material can be issued to it.</value></data>
```

A unit test fails if a code has no text in either file. Once your module is in `tests/complete-modules.txt`, another test fails if a check or unique constraint in your schemas is neither mapped nor listed in `Unmapped` with a reason.

## 4. A command

A command is a record; its handler does the work inside the transaction the command runner opened. The runner also retries deadlocks, handles the Idempotency-Key, and refuses callers whose employee isn't active.

```csharp
/// <summary>Issues material from a stock location to a production order (MFG-14, MFG-15).</summary>
public sealed record IssueMaterial(int ProductionOrderId, int ComponentItemId, int LocationId, decimal Quantity)
    : ICreateCommand<MaterialIssued>;

public sealed record MaterialIssued(int MaterialMovementId, int MovementId);

internal sealed class IssueMaterialHandler(ManufacturingDbContext db, IStockPosting stock, TimeProvider time)
    : ICommandHandler<IssueMaterial, MaterialIssued>
{
    public async Task<MaterialIssued> HandleAsync(IssueMaterial command, CancellationToken cancellationToken)
    {
        // Lock the parent document, then check (rule 2).
        var order = await db.ProductionOrders
            .FromSql($"SELECT * FROM production.production_order WHERE production_order_id = {command.ProductionOrderId} FOR NO KEY UPDATE")
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new ErpException(ManufacturingErrors.OrderNotFound, command.ProductionOrderId);
        if (order.Status is not ("RELEASED" or "IN_PROGRESS"))
        {
            throw new ErpException(ManufacturingErrors.OrderNotReleased, order.OrderNo); // MFG-14
        }

        // Change the running total in SQL (rule 3). issued_within_required turns too much into 409 (MFG-15).
        await db.ProductionOrderComponents
            .Where(c => c.ProductionOrderId == order.ProductionOrderId && c.ComponentItemId == command.ComponentItemId)
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.IssuedQuantity, c => c.IssuedQuantity + command.Quantity), cancellationToken);

        // Stock only through IStockPosting. It may answer 409 insufficient_stock; then nothing above is saved either.
        var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        var movementId = (await stock.PostAsync(
            [new StockMovementRequest(StockMovementType.ProdIssue, command.LocationId, command.ComponentItemId, command.Quantity, today)],
            cancellationToken))[0];

        // The document points at its movement; the composite foreign key keeps the two in agreement (INV-3).
        var issue = new MaterialMovement
        {
            ProductionOrderId = order.ProductionOrderId,
            ComponentItemId = command.ComponentItemId,
            LocationId = command.LocationId,
            Quantity = command.Quantity,
            MovementId = movementId,
            MovementType = "PROD_ISSUE",
        };
        db.MaterialMovements.Add(issue);
        await db.SaveChangesAsync(cancellationToken);
        return new MaterialIssued(issue.MaterialMovementId, movementId);
    }
}
```

Points to keep:

- **Who and when:** the employee is `ICurrentUser.EmployeeId`, never a field in the request. Today is `TimeProvider`, never `DateTime.Now` (banned at build time).
- **Posting dates and whole quantities:** `IStockPosting` checks its own movements. For a document date or line with no stock movement (an order line, a payment), inject `IPostingRules` and call `EnsureNotInFuture(date)` (CORE-7, 400 `posting_date_in_future`; just before the command commits it also refuses a date on or before the closed-period date an Admin set, 409 `posting_period_closed`) and `EnsureWholeQuantitiesAsync(lines)` (CORE-6, 400 `fractional_quantity`). It also refuses more than the 3 decimals quantities are stored with (400 `quantity_too_precise`), which the database would round without saying so. Planned and due dates may be in the future; don't check those.
- **Every movement needs its document in the same command** (INV-2), as the material movement above. If one is missing, the command fails just before it commits (500): that's a bug to fix, not a user error. Only stock count adjustments and reversals stand alone.
- **Correcting your own document:** `IStockPosting.ReverseAsync(movementId, reason)` posts the reversal (dated today, same location, item and quantity); undo your running totals in the same command.
- **Throw `ErpException`** for a broken rule. Everything the command wrote is rolled back.
- **Never** begin or commit a transaction, and never call `DbContext.Update` or `Attach` (both banned at build time).
- **Posted rows are final:** correct them with a reversing record, never by changing or deleting them.

## 5. An endpoint

Controllers only route: one command or one query per action.

```csharp
[ApiController]
[Route("api/production-orders")]
public sealed class ProductionOrdersController(ICommandRunner commands, ProductionOrderQueries queries) : ControllerBase
{
    /// <summary>Issues material to the order. 409 order_not_released, issue_exceeds_requirement or insufficient_stock.</summary>
    [HttpPost("{id:int}/material-issues")]
    [Authorize(Policy = ErpPolicies.WriteManufacturing)]
    [RequiresIdempotencyKey] // it changes stock
    public async Task<ActionResult<MaterialIssued>> IssueMaterial(int id, MaterialIssueRequest body, CancellationToken cancellationToken)
    {
        var issued = await commands.ExecuteAsync(new IssueMaterial(id, body.ComponentItemId!.Value, body.LocationId!.Value, body.Quantity), cancellationToken);
        return Created($"/api/production-orders/{id}/material-issues/{issued.MaterialMovementId}", issued);
    }

    [HttpGet("{id:int}")]
    public Task<ProductionOrderDetails> Get(int id, CancellationToken cancellationToken) => queries.GetAsync(id, cancellationToken);
}

/// <param name="ComponentItemId">The material: one of the order's components.</param>
/// <param name="LocationId">Where it's taken from.</param>
/// <param name="Quantity">How much, in the item's unit.</param>
public sealed record MaterialIssueRequest([Required] int? ComponentItemId, [Required] int? LocationId, [Range(0.001, 999_999_999)] decimal Quantity);
```

- **Every writing action names a policy** (`ErpPolicies.Write<Cycle>`, `WriteInventory` for stock counts and transfers, `Admin`), or an architecture test fails. Reads need none: anyone signed in may read.
- **`[RequiresIdempotencyKey]`** on posting actions: stock, money, running totals, status changes. Other writes may send a key too. Requests that carry a password say `[NoIdempotencyKey]`.
- **Validation attributes on a record go on the parameter**, as above. `[property: Required]` makes MVC throw (500).
- The XML comments become the Swagger descriptions, so write them for the person calling the API.

## 6. A query

A query class reads and nothing else; an architecture test fails if one saves, runs SQL that writes, or calls the command runner. Name it `<Something>Queries` and `AddQueries` registers it.

```csharp
/// <summary>Reads production orders.</summary>
public sealed class ProductionOrderQueries(ManufacturingDbContext db)
{
    public async Task<ProductionOrderDetails> GetAsync(int id, CancellationToken cancellationToken) =>
        await db.ProductionOrders.AsNoTracking()
            .Where(order => order.ProductionOrderId == id)
            .Select(order => new ProductionOrderDetails(order.ProductionOrderId, order.OrderNo, order.Status))
            .SingleOrDefaultAsync(cancellationToken)
        ?? throw new ErpException(ManufacturingErrors.OrderNotFound, id);

    public Task<Paged<ProductionOrderDetails>> ListAsync(PageRequest paging, CancellationToken cancellationToken) =>
        db.ProductionOrders.AsNoTracking()
            .OrderBy(order => order.OrderNo) // order first, so pages don't overlap
            .Select(order => new ProductionOrderDetails(order.ProductionOrderId, order.OrderNo, order.Status))
            .ToPageAsync(paging, cancellationToken);
}
```

Return response records, never entities. Reference codes go out with a label in the caller's language: `UnitCode = "PIECE"`, `UnitLabel = Labels.Unit("PIECE")` (`Erp.Shared.Resources.Labels`; add new codes to `Labels.resx` and `Labels.tr.resx`). A list action takes `[FromQuery] PageRequest paging` (`?page=1&pageSize=50`, at most 200). A handler may use a query class too: inside a command it reads the command's own changes.

## 7. Contracts with other cycles

Modules never reference each other. Where one cycle needs another's data changed, it calls a contract in `src/Erp.Shared/Contracts/<OwningModule>/`. Inject it into your handler like any service; it runs in your command's transaction, and its errors roll your command back.

| Contract | Owner | Used by | Rule | Today |
|---|---|---|---|---|
| `IStockPosting.PostAsync(movements)`, `ReverseAsync(movementId, reason)` | ceksioglu (Inventory) | everyone | INV-1 … INV-8 | real |
| `IAdminAccounts.EnsureEmployeeCanLeaveAsync(employeeId)` | ceksioglu (Core) | HR | CORE-9 | real |
| `IEmployees.CreateAsync`, `UpdateAsync`, `DeactivateAsync`, `ReactivateAsync` | ceksioglu (Core) | HR | CORE-2, CORE-9, CORE-10 | real |
| `ISalesPlanning.AddPlannedQuantityAsync(orderLineId, quantity)` | gmgunel (Sales) | P2M | MFG-8 | stand-in |
| `IRequisitionService.CreateForShortagesAsync(planId, lines, requiredBy)`, `WithdrawForPlanAsync(planId, planNo)` | ceksioglu (Purchasing) | P2M | MFG-23 | real |
| `IItemUnits.MarkShippedAsync(shipmentId, itemId, serialNumbers)`, `UndoShipmentAsync(shipmentId)` | ceksioglu (Manufacturing) | Sales | SAL-16, INV-9 | real |
| `IItemUnits.MarkReturnedAsync(returnId, serialNumbers)` | ceksioglu (Manufacturing) | Sales | SAL-16, SAL-17, INV-9 | real |
| `IItemUnits.MoveAsync(transferId, serialNumbers)`, `UndoMoveAsync(transferId)` | ceksioglu (Manufacturing) | Inventory | INV-9 | real |
| `IProductionOrderQueries.OpenOrdersForAsync(employeeId)` | ceksioglu (Manufacturing) | HR | HR-7 | real |

Each interface's comments say what it does, what it locks and which errors it gives.

**Stand-ins.** Until its owner registers the real one, a contract has a stand-in (`Erp.Shared/Contracts/Fakes`). It changes nothing, returns an empty answer (`0`, an empty list), logs a warning naming the owner, and records the call. Your tests can check what your code asked for:

```csharp
var calls = api.Services.GetRequiredService<ContractCallLog>().CallsTo<IItemUnits>(nameof(IItemUnits.MarkShippedAsync));
Assert.Contains(calls, call => call.Arguments[0] is int id && id == shipmentId);
```

The log is shared by your test class, so look for your own arguments rather than counting calls.

**Owning a contract.** Implement it in your module (`internal sealed class SalesPlanning : ISalesPlanning`) and register it in `AddServices`: `services.AddScoped<ISalesPlanning, SalesPlanning>()`. The host adds stand-ins only for contracts no module registered. Test it through your callers' endpoints, or through a test endpoint as `tests/Erp.IntegrationTests/Foundation/TestApi` does. Changing a contract's signature is a foundation pull request, agreed with its callers.

**HR:** `core.employee` belongs to Core, so HR changes it through `IEmployees`, inside its own hire and leave commands: `CreateAsync` gives the next E- number, and `DeactivateAsync` refuses to remove the last Admin who can sign in (409 `last_admin`). When a command changes only an `hr.employment` status (on leave, suspended), call `IAdminAccounts.EnsureEmployeeCanLeaveAsync` first, for the same check.

`ReactivateAsync` is for both a return from leave and a rehire. Call it before you change or add the `hr.employment` row: an open period that is `ON_LEAVE` or `SUSPENDED` means a return, and the employee signs in as before. Anything else is a rehire, and the employee's old account, if they have one, stays locked until an Admin has checked its roles and unlocks it (CORE-10, `POST /api/users/{id}/unlock`).

Core refuses to close a department that still has staff (HR-8, 409 `department_has_staff`). Someone counts up to and including the last day of their assignment, unless they've left the company. For that to hold while two people work at once, lock the department when you assign someone, and check it on the row you locked: `SELECT * FROM core.department WHERE department_id = {id} AND is_active FOR SHARE`. Closing it then waits for your command and counts the new assignment; if it was closed first, you get no row.

**Sales and Purchasing:** a new order must refuse an inactive customer or supplier (CORE-3). The rule-coverage report lists CORE-3 for both cycles, and counts a CORE-3 test only for the cycle whose test folder it's in.

## 8. Changing the schema

Never edit `database/schema/`. Add `database/migrations/NNNN-<what>.sql`, claim the number in your pull request, and add its `\ir` line to `database/install.sql` (see [database/migrations/README.md](../database/migrations/README.md)). Then run the migrator and `scripts/scaffold.sh <Module>`.

## 9. Tests

Every "Backend" rule of your cycle gets an HTTP-level test against the real API and PostgreSQL, tagged with its rule. A test class gets its own copy of the sample database, so it can change data freely.

```csharp
public sealed class MaterialIssueTests(ErpApi api) : IClassFixture<ErpApi>
{
    private readonly HttpClient production = api.LoginAs(ErpRoles.Production);

    [Fact]
    [Trait("Rule", "MFG-15")]
    public async Task Issue_above_required_quantity_is_rejected()
    {
        var order = await ReleasedOrderAsync(); // your helper: creates and releases an order through the API
        var movements = await api.QueryAsync<long>("SELECT count(*) FROM inventory.stock_movement");

        var response = await production.PostWithKeyAsync($"/api/production-orders/{order.Id}/material-issues",
            new { componentItemId = order.ComponentItemId, locationId = 1, quantity = order.RequiredQuantity + 1 });

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "issue_exceeds_requirement");
        Assert.Equal(movements, await api.QueryAsync<long>("SELECT count(*) FROM inventory.stock_movement"));
        await api.AssertConsistentAsync();
    }
}
```

- **Name tests after the rule's "Must be rejected" cases** where `backend-rules.md` has them.
- **Tests in one class share its database and run in any order.** Look rows up by the ids your test created; don't count rows another test may add, or rely on the order of codes you didn't choose. CI caught two foundation tests that passed locally only by luck.
- **Your test data helpers go in your test folder** (for example `tests/Erp.IntegrationTests/Sales/SalesData.cs`), not in `Infrastructure/ErpApi.cs`. Create data through the API where you can, so it passes the same rules as real data.
- **End every write test with `AssertConsistentAsync()`.** It fails if a running total doesn't match its documents, or a stock movement has no document. (Adjustments and reversals need none.)
- **An endpoint that uses up a limited quantity** (stock, an ordered or required quantity, an invoice balance) gets a 20-request test with `Http.ParallelAsync`: exactly as many succeed as there is quantity for. `StockPostingTests` has one.
- **Two requests that must take turns:** `LastAdminTests.AtOnceAsync` shows how to hold a lock from the test, so that both requests are waiting before either goes on.
- The fixture helpers are listed in [backend-plan.md](backend-plan.md#testing-xunit).

**Rule coverage.** `RuleCoverageTests` reads `backend-rules.md` and lists, per module, the "Backend" rules without a test tagged `[Trait("Rule", "<ID>")]`. The table is in each CI run's summary (the `integration` job). It fails only for modules in `tests/complete-modules.txt`, and for tags that name no rule. Add your module there in your final pull request: from then on CI fails if one of your rules loses its test, or a constraint in your schemas has no error.

Run the tests with `dotnet test` (Docker must be running). One class: `dotnet test --project tests/Erp.IntegrationTests --filter-class "*MaterialIssueTests"`.

## 10. Before you open a pull request

- It changes only your module's files (section 0): `git diff --stat origin/main...HEAD` shows nothing outside them.
- `dotnet build` has no warnings, and `dotnet test` passes.
- Every new error code has an English and a Turkish text.
- Every writing action names a policy; every posting action has `[RequiresIdempotencyKey]`.
- New rules have tagged tests, and write tests end with `AssertConsistentAsync()`.
- Schema changes are a new migration, with the entities generated again.
- The description says which rules the pull request covers. No AI attribution lines.
