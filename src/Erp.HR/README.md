# Erp.HR: Hire to Retire

Owner: **gmgunel**. Schema: `hr`. Writes need `ErpPolicies.WriteHR` (HR or Admin). No application API or screen reads or writes `hr.salary` in this release (CORE-8).

This folder is yours, with `tests/Erp.IntegrationTests/HR/`. Don't change files outside them: [backend-guide.md, section 0](../../docs/backend-guide.md#0-your-module-and-the-foundation) says what's yours and what to do when you need something else.

## Released screens

The shared React application on `main` includes employee-details correction (`/hr/employee-details`), hiring (`/hr/hire`), rehiring (`/hr/rehire`), assignment history (`/hr/assignment-history`), employment periods and temporary status (`/hr/employments/status`), and separation (`/hr/separation`). Separation in this prototype is recorded on the server's current date; it is not a backdated correction workflow. The old assignment preview is retired; its bookmark redirects to assignment history. Salary remains outside application scope (CORE-8).

## Start

1. Work from current `main`: branch each feature from it and open a pull request into `main` (guide, section 0).
2. Read [docs/backend-guide.md](../../docs/backend-guide.md) and the Hire to Retire section of [backend-rules.md](../../database/docs/backend-rules.md).
3. In `Data/tables.txt`, list `schema hr` and the shared tables you read (`table core.employee`, `table core.department`, …), then run `scripts/scaffold.sh HR`.
4. Register your context, errors, handlers and queries in `HrModule.AddServices` (guide, section 2).

## Contracts

| | Contract | What for |
|---|---|---|
| You call | `IEmployees` | `core.employee` belongs to Core. Create employees (they get the next E- number), change their details, and deactivate or reactivate them, inside your own hire and leave commands. Deactivating refuses to remove the last Admin who can sign in (409 `last_admin`). |
| You call | `IAdminAccounts` | Before a command changes only an `hr.employment` status (on leave, suspended, …), call `EnsureEmployeeCanLeaveAsync`: such a status also stops the employee signing in (CORE-2, HR-9). |
| You call | `IProductionOrderQueries` | HR-7: production orders an employee must hand over before leaving. The shared application uses the real Production implementation. |

The foundation already treats an employee as active only when `core.employee.is_active` is true and they have an ACTIVE employment that has started. The command runner refuses everyone else's writes, so you don't check that yourself.

## Rules you test

The `HR` entry in `tests/complete-modules.txt` holds the delivered scope to the catalogue and tagged-backend-rule checks. It does not expand release scope. CORE-8 is outside this release. HR-5 supports departures only on the server's current day, including a same-day hire or transfer and no open assignment. Historical departures require an authoritative cross-cycle last-recorded-transaction rule and are not supported here.

The catalogue explicitly lists `hr.position_position_code_key` and `hr.salary_monthly_salary_check` as constraints no application request can break: neither positions nor salaries have an application writer. Keep these exemptions only until the respective writer is added; then map its constraint and test the failure.

## Employee directory access in the prototype

Use synthetic employee data for this classroom prototype. The shared Core employee directory (`GET /api/employees` and `GET /api/employees/{id}`) is readable by any authenticated role and returns email and phone when present, as well as names, employee codes and active status. The list can include former employees when `includeInactive=true`. Correcting employee details remains HR/Admin-only via `PUT /api/hr/employees/{employeeId}/details`; there is no salary API in this release. Review directory access and data minimization before introducing real employee information.

## Assignment and history slice

Open the shared React application at `/hr/assignment-history` and sign in as HR or Admin. The retired standalone `/hr/assignments` bookmark redirects to this page. Use a disposable database for any rehearsal. No salaries are queried or displayed.

- `GET /api/hr/assignments/options?startsOn=YYYY-MM-DD`: active employees, departments and positions for data entry, supervisors available on the selected date (today if omitted), and a separate history list that includes former employees.
- `POST /api/hr/assignments`: create an assignment with an Idempotency-Key; the prior row ends the previous day. Validates dates, active employee/department/position and supervision, in one transaction.
- `GET /api/hr/assignments/history/{employeeId}`: SQL-backed history of all assignment periods for that employee, newest first. This is the HR report for this slice.

### Rehearse the shared HR application locally

Use the exact revision under review, the .NET 10 SDK and a fresh Docker Compose project with no real employee data. From the repository root in Bash, run:

```bash
demo_project="erp-hr-jury-$(date +%s)"
export ERP_DB_PORT=55433
docker compose -p "$demo_project" up -d --wait db
export ConnectionStrings__Erp="Host=127.0.0.1;Port=${ERP_DB_PORT};Database=erp;Username=erp;Password=erp_local"
ERP_DB_CONNECTION="$ConnectionStrings__Erp" dotnet run --project src/Erp.Migrator -- --seed
(cd web && npm ci && npm run api:types && npm run build)
(
  read -r -s -p "Rehearsal-only password (8+ characters, upper/lowercase and a digit): " DevelopmentUsers__Password
  printf '\n'
  export DevelopmentUsers__Password
  export Jwt__SigningKey="$(openssl rand -hex 48)"
  ASPNETCORE_ENVIRONMENT=Development dotnet run --project src/Erp.Api --no-launch-profile -- --urls http://127.0.0.1:55840
)
```

If either port is busy, choose a free local port and use it consistently. The example sets API credentials only for the rehearsal process; it does not overwrite existing user secrets. Open `http://127.0.0.1:55840/hr/assignment-history` on the same computer and sign in as `hr` with the rehearsal password. Use a sample employee with a current assignment that started before today. Pick a new department and position, use today's date, and save. The selected employee's history should show the new assignment and the previous assignment ending yesterday. Use **Refresh** to re-read without writing; the history selector may also include former employees. If a save outcome is unknown, use Retry with the same account and verify history before starting another write.

Stop the API with Ctrl+C, then run `docker compose -p "$demo_project" down -v` in the same shell to remove only the rehearsal project. This is an isolated synthetic rehearsal, not proof of a released build.

Physical relationship map (see [shared dictionary](../../database/docs/data-dictionary.md#hr) for columns):

```mermaid
erDiagram
    CORE_EMPLOYEE ||--o{ HR_EMPLOYMENT : works_in
    HR_EMPLOYMENT ||--o{ HR_ASSIGNMENT : keeps
    CORE_DEPARTMENT ||--o{ HR_ASSIGNMENT : hosts
    HR_POSITION ||--o{ HR_ASSIGNMENT : classifies
    HR_ASSIGNMENT o|--o{ HR_ASSIGNMENT : supervises
    HR_EMPLOYMENT ||--o{ HR_SALARY : records
```

This assignment slice covers HR-2, HR-3, and assignment supervision under HR-10. The workspace also includes hire, rehire and temporary status actions described below. The departure API below is a separate slice. Salary screens are outside scope.

The shared English assignment screen translates the known synthetic seed department and position labels only when both the business code and original name match. Turkish mode, renamed/custom labels, employee names, codes, dates, API payloads and PostgreSQL values are unchanged.

## Hire and rehire slice

These HR/Admin API actions record employment periods. They do not provision an ERP sign-in account, create a department assignment, change leave status or separate an employee.

| Route | Purpose |
| --- | --- |
| `POST /api/hr/employments` | Create a new employee through Core and open the first ACTIVE employment in the same transaction. Input: firstName, lastName, optional email and phone, and hiredOn (ISO date). |
| `POST /api/hr/employments/{employeeId}/rehire` | Reactivate the same employee, preserve earlier periods and open a new ACTIVE period. Input: hiredOn (ISO date), after the previous period's inclusive last day and no later than today. |
| `GET /api/hr/employments/{employeeId}/history` | Read recorded employment periods newest first, with stable status codes and localized labels. |

The separate shared `/hr/hire` and `/hr/rehire` screens both require an `Idempotency-Key`. If an outcome is unresolved, recover the same save rather than starting another operation. An opaque pending hire from the retired preview is still recoverable in the same browser tab and account; use the Hire page and re-enter the original values exactly. No write is retried automatically.

The shared React hire page (`/hr/hire`) keeps only the account, idempotency key and salted request fingerprint in its tab recovery record; it does not persist the raw hire details. After reload or re-login, re-enter the original details exactly and recover using the same key. A different account or different details cannot start another hire while the earlier one is unconfirmed. The receipt stays until the matching employment period is read back, or the API definitively refuses the hire. An unresolved response, session/permission failure or idempotency conflict retains the receipt. Opening the shared hire page in a supported browser converts recognized earlier raw React pending records to fingerprints without discarding their keys; it does not purge every historical storage location. If a record cannot be safely verified, no new hire is sent.

Hire recovery uses the same SHA-256 fingerprint on Web Crypto and a pinned SHA-256 browser fallback for the plain-HTTP prototype. The page still refuses the write without browser secure randomness for its request key. Use only synthetic data on HTTP; use HTTPS for real HR data. A fingerprint is a request-matching safeguard, not encryption or transport protection.

To rehearse on the isolated database as HR or Admin, hire a synthetic employee and verify the new period on the employment status page. Then select a separately prepared, eligible former employee, rehire them and check that the old period is still present. Do not simulate separation on the live database.

## Temporary employment status timeline

The employment status screen shows employment periods and temporary status history, and the separate assignment history screen includes employees who do not yet have assignments. Putting an active employee on leave or suspension and returning them to active updates the existing period; no new period or assignment is created. Hire, rehire and separation are distinct actions.

`POST /api/hr/employments/{employeeId}/status` requires the usual `Idempotency-Key` and `status`, `expectedEmploymentId`, `expectedStatus` and `expectedStatusEventId` from the selected record. Employment history returns `statusEventId` alongside the status in the same database query, and a successful status change returns the new event ID. Explicit `0` means no recorded event; omitting the field or passing null is a 400, so legacy clients must refresh and send it before writing. A stale period, status or event revision returns 409 before updates, even if the status has since changed back to the same name. A successful request appends a single `hr.employment_status_event` row in the same transaction, with the authenticated employee as actor and a UTC timestamp. PostgreSQL rejects direct updates, deletions and truncation of this log. Replays do not append; existing history is not backfilled.

`GET /api/hr/employments/{employeeId}/status-history?page=1&pageSize=20` is an HR/Admin-only SQL-backed list of those events, newest first. The same list drives the shared application timeline and renders the employee number of the actor, not their contact details. If the outcome of a write cannot be verified, only retry the same request, or check the refreshed records before entering a new one.

```mermaid
erDiagram
    employment ||--o{ employment_status_event : "period"
    core_employee ||--o{ employment_status_event : "verified actor"
```

For the standalone PostgreSQL report, run `psql -v employee_id=7 -f database/reports/h2r/employment-status-timeline.sql`
in an authorized HR database session (use only a verified synthetic ID for demos). The application UI uses its own HR/Admin-protected API.

For the assignment-history SQL report, use the approved read-only HR database role on the same PostgreSQL database as the app:

```sh
psql -v ON_ERROR_STOP=1 -v employee_id=7 -v assignment_id=10 -f database/reports/h2r/assignment-history.sql
```

Replace both example IDs with the employee ID and newly saved assignment ID from the rehearsal. The query returns that one assignment only if both IDs match, and no rows for a mismatched pair. It does not add a web page or endpoint.


## Permanent departure (same-day scope)

For HR or Admin, post to `/api/hr/employments/{employeeId}/separation` with the usual `Idempotency-Key`. Send the server's current day from assignment options as `leftOn`, a reason (`RESIGNED`, `RETIRED`, `TERMINATED` or `OTHER`), and `expectedEmploymentId`, `expectedStatus` and `expectedStatusEventId` from employment history. Same-day hire or assignment and no open assignment are supported. Dates in the past or future are refused; backdating needs an authoritative cross-cycle last-recorded-transaction policy (HR-5) that this API does not implement.

HR sees an actionable refusal with unfinished Production order numbers. Production uses its existing handover action before HR retries with refreshed records. A successful command closes the period and any open assignment on the same inclusive day and deactivates the employee in one transaction, keeping prior records available and honoring the last usable Admin rule. The temporary leave/suspension event log is unchanged; the departure's date, status and reason are stored on the closed employment period. After an inactive transition commits, tokens from earlier sessions no longer authenticate subsequent protected requests. This does not cancel responses that were already authorized and are in flight. Inactive employees cannot sign in or make protected writes. After returning from temporary leave or suspension, sign in again; earlier sessions do not resume.

Rehire is a separate action on a later date and keeps the same employee; an existing account remains locked until an Admin unlocks it. Use synthetic data for rehearsals.
