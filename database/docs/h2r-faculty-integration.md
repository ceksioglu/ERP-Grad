# H2R faculty model + ERP compatibility

Source credit: Mehmet Murat Albayrakoğlu, “Term Project: H2R Tables, SQL Code, and Data Dictionary” (3 December 2026), SQL, implementation notes and data dictionary. This migration adapts the model without copying the incoming standalone attachments into the repository.

| Faculty model | Integrated representation |
| --- | --- |
| employee ID, code, work email | Existing public.employee; unchanged integer ID, employee_no and email. hr.employee_directory presents the faculty names. |
| employment status and termination date | Added to public.employee; active controls the legacy is_active flag. Existing inactive rows with no known cause stay inactive without an invented termination date. Leave retains the assignment but blocks new sales orders under the existing activity policy. |
| department parent | Self-reference on the existing public.department; no direct self-parent. |
| position | hr.position catalog. Existing role titles remain, and the original four-argument assign_employee function maps them to catalog entries. |
| supervisor | Nullable historical supervisor assignment reference, checked at a new position assignment's start date. The saved reference is not automatically re-pointed if a supervisor later transfers. |
| assignment dates | Existing operational end boundary remains exclusive. The faculty-facing view displays inclusive end_date. |

The existing H2R lifecycle, accepted O2C guard, foreign keys, and old sales-order attribution are preserved. Indirect hierarchy/supervision cycle prevention, payroll, authentication, and permissions are outside this version.

## Clean test database only

Use PostgreSQL with `psql -v ON_ERROR_STOP=1` and run these files from `database/sql/` in order:

1. db_init.sql
2. o2c-database.sql
3. p2m-database.sql
4. h2r-prototype.sql
5. h2r-faculty-extension.sql
6. h2r-o2c-policy.sql
7. p2p_schema.sql
8. h2r-tests.sql, h2r-faculty-tests.sql, h2r-o2c-integration-test.sql, p2p-seed-regression.sql, o2c-business-cases.sql, p2m-business-cases.sql

**Do not run p2p_schema.sql on an existing database with data to preserve:** the pre-existing script resets the purchasing schema. This branch only fixes deterministic retrieval for the four multi-row seed inserts; P2P receipts do not yet post to the shared inventory ledger. The clean installation cannot establish P2P-to-O2C stock interoperability. That needs a separate posting bridge, one receipt-to-movement rule, and a regression (receive 10 once, sell 2, remain 8).
