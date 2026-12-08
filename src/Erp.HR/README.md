# Erp.HR: Hire to Retire

Owner: **gmgunel**. Schema: `hr`. Writes need `ErpPolicies.WriteHR` (HR or Admin); salary reads need `ErpPolicies.ReadSalaries` (HR or Admin).

This folder is yours, with `tests/Erp.IntegrationTests/HR/`. Don't change files outside them: [backend-guide.md, section 0](../../docs/backend-guide.md#0-your-module-and-the-foundation) says what's yours and what to do when you need something else.

## Start

1. Work from `cycle/h2r`: branch each feature from it and open a pull request into it (guide, section 0).
2. Read [docs/backend-guide.md](../../docs/backend-guide.md) and the Hire to Retire section of [backend-rules.md](../../database/docs/backend-rules.md).
3. In `Data/tables.txt`, list `schema hr` and the shared tables you read (`table core.employee`, `table core.department`, …), then run `scripts/scaffold.sh HR`.
4. Register your context, errors, handlers and queries in `HrModule.AddServices` (guide, section 2).

## Contracts

| | Contract | What for |
|---|---|---|
| You call | `IEmployees` | `core.employee` belongs to Core. Create employees (they get the next E- number), change their details, and deactivate or reactivate them, inside your own hire and leave commands. Deactivating refuses to remove the last Admin who can sign in (409 `last_admin`). |
| You call | `IAdminAccounts` | Before a command changes only an `hr.employment` status (on leave, suspended, …), call `EnsureEmployeeCanLeaveAsync`: such a status also stops the employee signing in (CORE-2, HR-9). |
| You call | `IProductionOrderQueries` | HR-7: production orders an employee must hand over before leaving. A stand-in until P2M builds it. |

The foundation already treats an employee as active only when `core.employee.is_active` is true and they have an ACTIVE employment that has started. The command runner refuses everyone else's writes, so you don't check that yourself.

## Rules you test

Every "Backend" rule starting with HR (HR-9 is already covered by the foundation's sign-in tests), plus CORE-8: only HR and Admin read salaries. The rule-coverage table in each CI run's summary lists the ones still without a test. When none are left, add `HR` to `tests/complete-modules.txt` in your final pull request.
