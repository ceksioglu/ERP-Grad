# Business Rules

Every business rule of the ERP, with its number and what enforces it. Code comments and tests use the same numbers: search for `MFG-15` in `src` and `tests` to find where a rule is applied and how it's tested.

Every rule here is built and on `main`, except the ones under [Left out of this release](#left-out-of-this-release). Changes the team discussed, with what was decided and why, are in [rule-proposals.md](rule-proposals.md).

## How to Read the Tables

**Enforced by** says what stops a request that breaks the rule:

| Value | Meaning |
| --- | --- |
| Constraint | A foreign key, check, unique or exclusion constraint. Always enforced, even for SQL typed by hand. |
| DB function | A trigger in the database: the stock balance update, or the block on changing posted records. |
| Backend | The API enforces it. Nothing in the database does. |
| Constraint + backend | The database enforces a limit on a stored total. The API updates that total in the same transaction as the document. |
| Not in this release | Left out on purpose. See [Left out of this release](#left-out-of-this-release). |

Names in `code` are the constraints and triggers in the database. The [data dictionary](data-dictionary.md) lists them all.

**Must be rejected** names the acceptance cases. They come from the test scripts of the first version (see [History](#history)); use them as a checklist when you test a rule.

CI fails if a rule marked "Backend" has no test tagged with its number.

## Left out of this release

Decided on 22 December 2026, to finish by the deadline. The database already has the salary table.

| What | Rule | Now | Before it can be built |
| --- | --- | --- | --- |
| Salaries | CORE-8 | `hr.salary` has sample rows only. No API or screen reads or writes it, so nobody can see a salary through the app. | An API that allows only the roles in `ErpPolicies.ReadSalaries`, HR and Admin, with a test tagged CORE-8. Then CORE-8 goes back to "Backend". |

## Rules for Every Backend Write

1. **Use one transaction** for a document, its stock movement and the running totals it changes.
2. **Lock before checking.** Lock the parent row (`SELECT ... FOR NO KEY UPDATE`), then check, then write. Without the lock, two users can both pass the same check.
3. **Change running totals in SQL**, for example `SET paid_amount = paid_amount + 100`. Never write back a value calculated earlier in the backend.
4. **Correct mistakes with a reversing record.** Never edit or delete a posted one. Goods receipts and production receipts have no reversal in this release (P-5 in [rule-proposals.md](rule-proposals.md)).
5. **Post stock movements in order of location, then item.** Otherwise two transactions can block each other. PostgreSQL then cancels one, and the backend must retry it.
6. **Use the constraint name to choose the error message.** For example, `stock_not_negative` means there isn't enough stock, and `posted_records_are_final` means someone tried to change a posted record.
7. **Save only the columns that changed.** Updating every column of an issued invoice, receipt or payment is rejected, even if the values are the same. In EF Core, avoid `DbContext.Update` for these.
8. **Check running totals in your tests.** `database/tests/consistency-checks.sql` lists every total that doesn't match its documents, and every stock movement without one.

## Shared Master Data

| ID | Rule | Enforced by | Must be rejected |
| --- | --- | --- | --- |
| CORE-1 | An item has at least one role: purchasable, manufacturable, consumable or sellable. A sellable item has a list price. | Constraint: `item_has_role`, `sellable_has_price` | |
| CORE-2 | Whoever creates or records a document must be an active employee. Check again if that person is changed. | Backend | `h2r-o2c-integration-test.sql`: new sale by an inactive employee |
| CORE-3 | New orders can't use an inactive customer or supplier. | Backend | |
| CORE-4 | Tax numbers are unique. Amounts and quantities can't be `NaN`. | Constraint: `customer_tax_number_key`, `supplier_tax_number_key`, and checks on each amount and quantity | |
| CORE-5 | An item's unit of measure can't change once it has stock or transactions. | Backend | |
| CORE-6 | Items counted in pieces can't have fractional quantities, and neither can items with serial numbers, whatever their unit. | Backend, using `core.unit_of_measure.allows_fractions` and `core.item.is_serialized` | |
| CORE-7 | Posting dates (receipts, shipments, payments, stock counts) can't be in the future, nor on or before the closed-period date. Only an Admin sets that date, only before today, and only forward; it's empty until first set. Planned and due dates can be anything. | Backend: `IPostingRules`, with the closed-period date in `core.closed_period` | |
| CORE-8 | Only authorized roles can read salaries. | Not in this release | |
| CORE-9 | At least one Admin can always sign in: an account with the Admin role that no Admin has locked, whose employee is active. Locking an account, changing its roles or making its employee inactive can't take the last one away. A lockout after wrong passwords ends by itself, so that account still counts. | Backend | |
| CORE-10 | When a former employee is rehired, their old account stays locked until an Admin unlocks it, so nobody gets their earlier roles back without an Admin deciding it. Coming back from leave or suspension doesn't lock it. | Backend | |
| CORE-11 | A serial-numbered item is made, not bought: it can't be purchasable, because only a production receipt gives each unit its serial number. Whether an item has serial numbers can't change once it has stock or transactions. Stock counts and their adjustments leave serial-numbered items alone. | Constraint `serialized_not_purchasable` for not purchasable. Backend for the rest. | |

## Inventory

| ID | Rule | Enforced by | Must be rejected |
| --- | --- | --- | --- |
| INV-1 | Movement quantities are positive. The movement type decides whether stock goes in or out. | Constraint: `stock_movement_quantity_check`, and `direction_matches_type`, with the direction stored in the movement type table | Receipt of zero units |
| INV-2 | Every movement belongs to exactly one source document, and each document line posts only once. | Constraint for posting once (each document's movement is unique) and for the movement type each document uses. Backend for movements without a document. | Issue without order line; Receipt with order line; Receipt without source document; Duplicate receipt line; Production receipt movement without source document; Production receipt posted twice |
| INV-3 | A movement has the same type, item, quantity, location, date and employee as its source document. A shipment posts `SALE_ISSUE`, a goods receipt `RECEIPT`, and so on. | Constraint for type, item, quantity and location (foreign keys such as `shipment_matches_movement`). Backend for the rest. | |
| INV-4 | Stock at a location can't go negative. | DB function: `update_stock_balance`, stopped by `stock_not_negative` | Insufficient stock; Issue from a location without stock; Ship a second table that was never produced; `o2c-demo.sql`: issue without stock |
| INV-5 | Backdated movements can't make stock negative on any earlier date. | Backend | Issue dated before receipt; Backdated issue breaks later stock; Backdated issue before opening stock; Ship before the table was produced |
| INV-6 | Posted movements can't be changed, deleted or truncated. | DB function: `keep_stock_movement` | Posted movement deletion |
| INV-7 | Balances change only through movements. | DB function: `keep_stock_balance` | Direct modification of stock balance |
| INV-8 | Transfers, adjustments, returns and reversals are posted as their own movement types. A transfer posts one movement out and one in. | Constraint for matching items and quantities (`transfer_matches_out`, `transfer_matches_in`), for the direction (`REVERSAL_OUT` undoes stock in, `REVERSAL_IN` undoes stock out: `reversal_matches_original`), and for reversing a movement only once. A reversal can't itself be reversed, so post a new movement. | |
| INV-9 | Each unit of a serial-numbered item in stock has one location, and its stock moves only with its serial number named: a production receipt places it, a transfer moves it, a shipment takes it away, a customer return brings it back, and reversing a transfer, or a shipment whose order line was never invoiced, puts the same units back. A production receipt can't be reversed in this release. A unit can't leave before the day it came. A unit whose location was never recorded can't be shipped or moved until somebody records it. A serial-numbered item can't be a material, because issues don't name units. | Constraint for the location, its day and the units of a transfer or return. Backend for the rest: `IItemUnits`, and three checks before every commit: a shipment has one serial number for each unit it took, and none once it's reversed; a customer return has one for each unit it brought back; and a location never has more serial numbers than stock. | |

## Order to Cash (`sales`)

| ID | Rule | Enforced by | Must be rejected |
| --- | --- | --- | --- |
| SAL-1 | An order starts as a draft and needs at least one line to be confirmed. | Backend | Direct confirmed insert; Empty order confirmation |
| SAL-2 | A confirmed order cannot be edited or deleted. It may be cancelled only when net unreversed shipped quantity is zero, no billing history exists, and no linked production blocks cancellation (P-6). Reversed unbilled shipments remain in the audit trail. | Backend. The command locks the order; planning new production for it takes a shared lock. | Confirmed header change/deletion; live shipment or billing history; open production plan or a closed plan with receipts/unfinished orders; second cancellation; unauthorized cancellation; racing new production link or shipment |
| SAL-3 | Lines can be added, changed or deleted only on a draft, and can't move to another order. | Backend | Confirmed line change; Move line to another order |
| SAL-4 | Ordered items are active and sellable. | Backend | Non-sellable item; Inactive item |
| SAL-5 | Line numbers are positive and unique in the order, quantities are positive and prices aren't negative. Currency is a three-letter code. | Constraint: checks and unique keys | Repeated line number; Zero line number; Zero line quantity; Negative unit price; Invalid currency format |
| SAL-6 | Shipping needs a confirmed order dated on or before the shipping date. | Backend | Draft stock issue; Issue before order |
| SAL-7 | The shipped item is the ordered item. | Constraint: `shipment_matches_order` | Issue mismatched item |
| SAL-8 | The shipped quantity can't exceed the ordered quantity. | Constraint + backend: `shipped_within_ordered` | Issue above ordered quantity; `o2c-demo.sql`: more units than ordered |
| SAL-9 | An invoice bills only goods that have shipped, and the same goods can't be billed twice. An order can have several invoices. The invoice date can't be before the order date or the shipments it bills. | Constraint + backend: `invoiced_within_shipped`. Backend for the dates. | Invoice before full shipment (now: billing more than was shipped) |
| SAL-10 | Prices exclude tax. The invoice subtotal is the sum of `ROUND(quantity * unit_price, 2)` per invoice line. Tax is `ROUND(line amount * tax_rate / 100, 2)` per line, added up. Ignore any totals sent by the caller. | Backend | |
| SAL-11 | The due date is on or after the issue date. A free order can have an invoice for zero. | Constraint: `due_after_issue` | Invoice due before issue date |
| SAL-12 | A payment is positive, belongs to an existing invoice and isn't dated before it. | Constraint: `customer_payment_amount_check` and the foreign key. Backend for the date. | Payment without invoice; Payment dated before invoice; Zero payment |
| SAL-13 | Payments can't exceed the invoice total. | Constraint + backend: `paid_within_total` | Overpayment by one cent; `o2c-demo.sql`: overpayment |
| SAL-14 | Payments, shipments, returns and credit notes can't be changed, deleted or truncated. Reversing a payment adds a row for the same amount and lowers the invoice's paid amount. | DB function: `keep_customer_payment`, `keep_shipment`, `keep_sales_return`, `keep_credit_note`. Backend for the paid amount. | Posted payment change |
| SAL-15 | An issued invoice cannot be edited or deleted. A fully credited invoice with no effective collections, refunds or stock returns can be cancelled while its original posting period remains open; its billed quantities become available for replacement. A financial credit can be reversed once with a matching append-only record unless it covers a stock return, would leave an unsupported refund, or would leave the returned goods undercredited in net or VAT. No automatic cash or stock movement occurs. | DB function `keep_customer_invoice`, constraints `cancelled_invoice_is_credited` and `credit_note_reverses_credit_note_id_key`, and backend | Posted invoice change; uncredited, paid, or returned invoice cancellation; reversing a returned or already reversed credit |
| SAL-16 | Shipping a serialized item marks its unit as shipped and links it to the shipment. A return names the units that come back, each shipped on that order line and not returned yet. | Constraint for the link: `unit_matches_shipment`, `returned_unit_matches_shipment`. Backend for updating the unit. | |
| SAL-17 | Returned goods are covered by a credit note for the same order, and can't exceed what was shipped. Cap the return credit at the remaining invoice net and VAT separately after earlier credits; zero-value return notes keep a stock audit link. Before the invoice exists, reverse the shipment's movement instead. | Constraint + backend: `returned_within_shipped`, `return_matches_credit_note` | |
| SAL-18 | Credit notes for an invoice can't exceed its total. | Constraint + backend: `credited_within_total` | |
| SAL-19 | A refund cannot exceed the current overpayment. Its recording can be reversed once with a same-invoice, same-type, same-amount ledger entry in an open period, restoring only refund headroom. New payments cannot exceed the balance due: total - credited - paid + refunded. | Constraint + backend: `refunded_within_overpaid` | Excess refund; duplicate, cross-invoice, non-refund or closed-period refund reversal |

## Plan to Manufacture (`engineering`, `planning`, `production`)

| ID | Rule | Enforced by | Must be rejected |
| --- | --- | --- | --- |
| MFG-1 | BOMs, routings, plan lines and production orders are for manufacturable items. Components are consumable. Only serialized items have serial numbers. | Backend | Plan line for a non-manufacturable item |
| MFG-2 | No item can be a component of itself at any depth. Check when a line is added or changed, and when the BOM's own item changes. Allow one BOM change at a time during the check. | Backend | BOM lists its own parent; BOM cycle legs -> seat -> legs; BOM cycle three levels deep (table -> legs -> seat -> table) |
| MFG-3 | An approved BOM has an approver, and approved BOMs for one item can't overlap in time. | Constraint: `approved_bom_has_approver`, `approved_bom_no_overlap` | |
| MFG-4 | An approved BOM can't be edited. Create a new revision. | Backend | |
| MFG-5 | Plan lines stay inside the plan period, including when the period changes. A sub-assembly that approval would have to start making before the period is bought instead, if it can be. | Backend | Plan line outside plan period; Plan period shrunk below its lines |
| MFG-6 | A plan line for a customer order has the same item as the order line. | Constraint: `plan_line_matches_sale` | Plan line item differs from sales order line item |
| MFG-7 | That customer order is confirmed and dated on or before the planned start. | Backend | Plan line for a draft sales order; Plan line starts before the order date |
| MFG-8 | The quantity planned for an order line can't exceed the quantity ordered, and what plans still have to make for it can't exceed what's left to ship: checked when planning more for it and when approving the plan. Closing a plan gives back to each order line what its plan lines planned but their production orders didn't receive. | Constraint + backend: `planned_within_ordered` | Plan line above ordered quantity; Plan line for goods already shipped |
| MFG-9 | A production order is created with the item's approved routing and a BOM that is approved and in effect on the planned start. Check the BOM again if it changes: it isn't ended or retired while an unfinished production order needs it, or while an approved plan's line planned with it has quantity left to order. The routing can be replaced or retired, because the order keeps the operations it copied. | Backend | Production order with a draft BOM |
| MFG-10 | Production orders that aren't cancelled can't exceed the plan line quantity, counting a completed order at what it received, and the line can't be cut below them. Completing an order short gives the rest back to its plan line. | Constraint + backend: `assigned_within_planned` | Production orders above plan line quantity |
| MFG-11 | Components and operations come from the order's own BOM and routing. | Constraint: `order_matches_bom`, `order_matches_routing`, `component_matches_bom`, `operation_matches_routing` | Operation from another item routing; Component not in the order BOM; Switch BOM of an order that has components |
| MFG-12 | Production starts only from an approved plan. A production order's dates are inside the plan's period, and the BOM in effect on its start is the one in effect on its plan line's start, so it uses the material the plan was planned with. | Backend | |
| MFG-13 | Status changes follow a fixed order, and completed orders can't be reopened. Starting needs a start date and completing needs a finish date, which isn't before the order's last receipt. | Constraint for the dates: `started_order_has_start`, `completed_order_has_finish`. Backend for the order, and for the last receipt. | |
| MFG-14 | Materials are issued only to released or in-progress orders, and not before the order's actual start once it has one. | Backend | Issue to a planned (not released) order; Issue to a completed order |
| MFG-15 | Issued material can't exceed the required quantity. The required quantity comes from the BOM and can't be raised by hand. | Constraint + backend: `issued_within_required` | Issue above required quantity |
| MFG-16 | Goods are received only from in-progress or completed orders, not before the actual start, and from a completed order not after it finished. Once its plan is closed, an order takes no more receipts. | Backend | Receipt from a not-started order; Receipt before order start |
| MFG-17 | Received goods can't exceed the planned quantity, and the planned quantity can't be cut below what was received. | Constraint + backend: `received_within_planned` | Receipt above planned quantity |
| MFG-18 | Materials must be issued before finished goods are received. | Backend | |
| MFG-19 | A receipt of a serial-numbered item lists exactly one serial number per unit received. | Backend | More serial numbers than units received |
| MFG-20 | Posted issues and receipts can't be changed or deleted. | DB function: `keep_material_movement`, `keep_production_receipt` | Posted material issue changed; Posted production receipt deleted |
| MFG-21 | Cancelling an order returns its unused materials to stock. | Backend, with `PROD_RETURN` movements | |
| MFG-22 | Quantities are positive and can't be `NaN`. | Constraint: checks on each quantity | NaN planned quantity; NaN issue quantity; NaN receipt quantity |
| MFG-23 | Material shortages create purchase requisitions, linked by `production_plan_id`. Closing the plan cancels its requisition if Purchasing hasn't approved it yet. | Constraint for the link. Backend for creating and withdrawing them. | |

## Purchase to Pay (`purchasing`)

The [P2P data dictionary](p2p-data-dictionary.md#where-each-rule-is-enforced) also names the backend file and the tests of each rule.

| ID | Rule | Enforced by |
| --- | --- | --- |
| PUR-1 | Requested and ordered items are active and purchasable. Received items too. | Backend |
| PUR-2 | An order line has the same item as its requisition line. A requisition is closed once every line is on an order that isn't cancelled, and approved again when a line comes off its last one. | Constraint: `order_matches_requisition`. Backend for the status. |
| PUR-3 | Approved requisitions and orders have an approver. | Constraint: `approved_requisition_has_approver`, `approved_order_has_approver`, `approved_invoice_has_approver` |
| PUR-4 | A receipt takes its supplier from its order, and its lines belong to that order. Record it after inspection, because it can't be changed afterwards. | Constraint: `receipt_line_matches_receipt`, `receipt_line_matches_order` |
| PUR-5 | Goods are received only on open orders, and not before the order date. | Backend |
| PUR-6 | The received quantity is accepted plus rejected, so it isn't stored. Rejections need a reason. | Constraint: `receipt_line_not_empty`, `rejection_has_reason` |
| PUR-7 | The accepted quantity can't exceed the ordered quantity. | Constraint + backend: `received_within_ordered` |
| PUR-8 | Each receipt line with accepted goods posts one stock movement, for the accepted quantity only. | Constraint: `accepted_goods_have_movement`, `receipt_line_matches_movement` |
| PUR-9 | An invoice has the same supplier and currency as its order, isn't dated before it, and each supplier's invoice numbers are unique among its invoices that aren't cancelled. Each supplier's credit note numbers are unique too. | Constraint: `invoice_matches_order`, `supplier_invoice_number_used_once`, `supplier_credit_note_supplier_id_credit_note_no_key`. Backend for the date. |
| PUR-10 | Invoice totals equal the sum of the lines plus tax. | Backend |
| PUR-11 | Each invoice line bills one receipt line, and the billed quantity can't exceed the accepted quantity. If the invoice arrives before the goods, record it without lines and add them later. | Constraint + backend: `invoice_line_matches_receipt`, `billed_within_accepted` |
| PUR-12 | Three-way matching compares the stored order, receipt and invoice. Nobody types in the figures. An invoice line passes the price check when its net amount differs from quantity × order price by no more than the lower of 1.00 TRY and 0.5% of that amount, or when the invoice's credit notes take off everything its lines billed above that, and the VAT on it. Payments check it again, in case the credit note was reversed. | Backend |
| PUR-13 | Only approved invoices can be paid, and disputed ones can't. | Constraint for the approver: `paid_invoice_has_approver`. Backend for disputes. |
| PUR-14 | A payment has the same supplier and currency as the invoices it pays, and isn't dated before them. | Constraint: `allocation_matches_payment`, `allocation_matches_invoice`. Backend for the date. |
| PUR-15 | Payments can't exceed the invoice total, and a payment is assigned to invoices in full: no more and no less than its amount. | Constraint + backend: `paid_within_total`, `allocated_within_payment` |
| PUR-16 | Payments can't be changed or deleted. Reversing one reduces the invoice's paid amount. | DB function: `keep_supplier_payment`, `keep_payment_allocation`. Backend for reversals. |
| PUR-17 | Received orders and approved invoices can't be edited. Invoices can't be deleted, so cancel them instead. Invoice lines can be added, but not changed or deleted. | DB function for invoices (`keep_supplier_invoice`, `keep_approved_supplier_invoice`, `keep_supplier_invoice_line`): until approval only the header can be corrected, and afterwards only its running totals and status. Backend for orders. |
| PUR-18 | Only accepted goods can be returned to the supplier, up to the accepted quantity. If a replacement is coming, also lower the order line's received quantity. | Constraint + backend: `returned_within_accepted` |
| PUR-19 | Supplier credit notes can't exceed the invoice total and aren't dated before it, and supplier refunds can't exceed what we overpaid. New payments can't exceed the balance due: total - credited - paid + refunded. | Constraint + backend: `credited_within_total`, `refunded_within_overpaid`. Backend for the date and for payments after a credit note. |

## Hire to Retire (`hr`)

| ID | Rule | Enforced by | Must be rejected |
| --- | --- | --- | --- |
| HR-1 | An employee has one open department assignment, and periods can't overlap. | Constraint: `assignment_no_overlap` | |
| HR-2 | Assigning needs an active employee and department, on a date inside the employment period and not in the future. | Backend | |
| HR-3 | A transfer ends the current assignment the day before the new one starts, so the new start must be later than the current one. | Backend | `h2r-tests.sql`: same-day transfer |
| HR-4 | Leaving ends the employment period and the assignment, sets its status to `TERMINATED` or `RETIRED`, and deactivates the employee, in one step, on a date that isn't in the future. Documents they created keep their name. | Backend. The status and reason are also held by constraints such as `leaving_has_status`; foreign keys keep the documents. | |
| HR-5 | Employees can leave on the day they started or transferred, and with no open assignment. Leaving is recorded on the day itself, not backdated, so it can't be before their last recorded transaction. | Backend | |
| HR-6 | Former employees can be assigned again only after being rehired, which starts a new employment period. | Constraint for the periods: `employment_no_overlap`. Backend for rehiring. | `h2r-tests.sql`: assigning a separated employee |
| HR-7 | Open work, such as production orders, is handed over before an employee leaves. | Backend | |
| HR-8 | Employees are deactivated only through HR-4 or HR-9, and a department with staff can't be closed. | Backend | |
| HR-9 | Employees on leave or suspended keep their assignment but are inactive, so they can't create documents. | Backend | |
| HR-10 | A supervisor is a different employee whose assignment covers the start date. No one can be their own supervisor, directly or through others. The same goes for parent departments. | Constraint for direct cases: `assignment_not_own_supervisor`, `department_not_own_parent`. Backend for the rest. | |

## Calculations

### Planning and production

| Value | Formula |
| --- | --- |
| Material needed per plan line | `planned_quantity * quantity_per * (1 + scrap_percent / 100) / base_quantity`, rounded up: to whole units, or to 3 decimals where the unit has fractions. That's what one production order for the whole line requires. Uses the approved BOM in effect on the planned start, which is also the needed-by date. |
| Material required per production order | The same formula and rounding, using the order's own BOM. Later orders of the same plan line take what's left of the need of all its orders together, so splitting a line doesn't need more than the plan bought: 20 tables at 1.05 panels need 21, as 11 and then 10. A completed order counts at what it received. An order never requires less than its own need rounded down, or than one unit (0.001 where the unit has fractions). So orders that each need less than that can require more together than the plan bought: 20 tables at 0.3 panels need 6, but 20 orders for one table each require 20. The order's page shows how much more the line's orders require so far than one order for the same quantity would. A later order can take less and make up for it: 7 tables need 3, and orders for 1, 1 and 5 require 3. What isn't made up has to come from stock or be bought separately. |
| Operation minutes | Setup minutes are copied from the routing. Run minutes are `run_minutes_per_unit * planned_quantity`. |
| Stock used for planning | The total on hand across all locations, less what other approved plans and their unfinished production orders still need of it and haven't been issued. A plan that makes some of what it needs for stock claims only the rest; what it makes for a customer order doesn't lower its claim. Saved once per plan and item, with the claim. Open purchase orders aren't counted. |

## History

The first version kept its rules in PL/pgSQL functions and its reports in views. In December 2026 the database was rebuilt around a shared `core` schema and the rules moved to constraints and the backend. The first version's code and test files, such as `o2c-business-cases.sql`, are in git at commit `0e92969`.

### Reporting views that were removed

Their figures now come from the API and the SQL files in [database/reports](../reports).

| View | What it shows |
| --- | --- |
| `inventory.stock_balance` | Stock in minus stock out, per location and item. Now a table. |
| `sales.customer_invoice_balance` | Invoice total, paid amount, and total minus paid. |
| `purchasing.supplier_invoice_balance` | The same for suppliers: `PAID` when fully paid, `PARTIALLY_PAID` when above zero, otherwise `UNPAID`. |
| `purchasing.v_po_fulfillment_status` | Received, rejected, billed and pending quantity per order line. Its query double-counted lines with several receipts or invoices. |
| `purchasing.v_three_way_match_audit` | Quantity variance is billed minus accepted. Price variance is invoice price minus order price. Amount variance is billed value minus accepted value at the order price. |
| `planning.material_requirement_net` | Per plan and component: total needed minus stock on hand, never below zero, and the earliest needed-by date. |
| `hr.current_employee_assignment` | Active employees with their open assignment. |

### Code names

Codes changed to English. The API sends each one with a label in the user's language.

| Used for | Old to new |
| --- | --- |
| BOM, routing | `TASLAK` → `DRAFT`, `ONAYLI` → `APPROVED`, `GECERSIZ` → `OBSOLETE` |
| Production plan | `TASLAK` → `DRAFT`, `ONAYLANDI` → `APPROVED`, `KAPANDI` → `CLOSED` |
| Production order | `PLANLANDI` → `PLANNED`, `SERBEST` → `RELEASED`, `DEVAM_EDIYOR` → `IN_PROGRESS`, `TAMAMLANDI` → `COMPLETED`, `IPTAL` → `CANCELLED` |
| Operation | `BEKLIYOR` → `WAITING`, `DEVAM_EDIYOR` → `IN_PROGRESS`, `TAMAMLANDI` → `COMPLETED` |
| Serialized unit | `STOKTA` → `IN_STOCK`, `SEVK_EDILDI` → `SHIPPED`, `HURDA` → `SCRAPPED` |
| Customer type | `BIREYSEL` → `INDIVIDUAL`, `KURUMSAL` → `CORPORATE` |
| Item category | `HAMMADDE` → `RAW_MATERIAL`, `YARI_MAMUL` → `SEMI_FINISHED`, `BILESEN` → `COMPONENT`, `SARF_MALZEME` → `CONSUMABLE`, `MAMUL` → `FINISHED_GOOD` |
| Unit of measure | `ADET` → `PIECE`, `PAKET` → `PACK`, `TAKIM` → `SET`. Metric units stay the same. |

### Review issues

The 49 issues from the 4 December 2026 review and the rules that resolve them. All are resolved except 45, salaries, which are left out of this release. "Rebuild" means the new schema or install scripts fixed it without a business rule.

| # | Issue | Resolved by |
| --- | --- | --- |
| 1 | P2P doesn't install: two-row inserts with `RETURNING ... INTO` | Rebuild |
| 2 | P2P sample data uses the wrong order line for chair seats | Rebuild |
| 3 | Purchased goods never reach stock | PUR-8 |
| 4 | Rerunning the P2P script deletes all purchasing data | Rebuild |
| 5 | Simultaneous payments can overpay a supplier | PUR-15 |
| 6 | Payments aren't checked against the invoice's supplier, currency or payment total | PUR-14, PUR-15 |
| 7 | O2C doesn't install after P2P | Rebuild |
| 8 | Two receipt tables use the same numbers | Rebuild |
| 9 | No stock transfers between locations | INV-8 |
| 10 | Material shortages don't reach purchasing | MFG-23 |
| 11 | Only new sales orders check for an active employee | CORE-2 |
| 12 | A draft order can be given to an inactive employee | CORE-2 |
| 13 | Inactive customers and suppliers can be used | CORE-3 |
| 14 | Shipped serialized units stay marked in stock | SAL-16 |
| 15 | Employees can leave with open production orders | HR-7 |
| 16 | O2C installs over the Activity Set 1 tables, then fails | Rebuild |
| 17 | Receipts accept the wrong supplier, order line, status or date | PUR-4, PUR-5 |
| 18 | More can be received than ordered | PUR-7 |
| 19 | One receipt can be billed twice | PUR-11 |
| 20 | Invoices accept the wrong supplier and totals | PUR-9, PUR-10 |
| 21 | Three-way match figures are typed in | PUR-12 |
| 22 | Disputed or unmatched invoices can be paid | PUR-13 |
| 23 | Voided or deleted payments leave the invoice marked paid | PUR-16 |
| 24 | Received orders and paid invoices can be edited | PUR-17 |
| 25 | The purchase fulfillment view double-counts | Rebuild |
| 26 | Purchase orders can be approved without an approver | PUR-3 |
| 27 | Requisition and order items can differ or be non-purchasable | PUR-1, PUR-2 |
| 28 | Sample payments are posted with future dates | Rebuild |
| 29 | Finished goods can be received without using materials | MFG-18 |
| 30 | Raising the required quantity bypasses the material limit | MFG-15 |
| 31 | Completed orders can be reset or cut below what was received | MFG-13, MFG-17 |
| 32 | Cancelling an order strands its materials | MFG-21, INV-8 |
| 33 | Plan lines can be cut below their orders, and unapproved plans can start | MFG-10, MFG-12 |
| 34 | Changing a BOM's item bypasses the loop check | MFG-2 |
| 35 | Approved BOMs can overlap or be edited | MFG-3, MFG-4 |
| 36 | Materials can be issued before the order starts | MFG-14 |
| 37 | Original gap: no order cancellation, returns or stock corrections. | SAL-2, SAL-17, SAL-18, SAL-19, INV-8 |
| 38 | `TRUNCATE` can erase customer payments | SAL-14 |
| 39 | Free orders can't be invoiced | SAL-11 |
| 40 | A manual movement number can block a later receipt | Rebuild |
| 41 | Fractional pieces, far-future dates and unit changes are accepted | CORE-5, CORE-6, CORE-7 |
| 42 | Separation fails for existing employees and same-day leavers, and rehiring is blocked | HR-5, HR-6 |
| 43 | Employees and departments can be deactivated outside HR | HR-8 |
| 44 | Assignment periods can overlap, and long job titles fail | HR-1, Rebuild |
| 45 | Salaries have no access control | CORE-8 |
| 46 | No install script or migrations, and a failed `db_init.sql` leaves a partial install | Rebuild |
| 47 | 35 foreign keys have no index | Rebuild |
| 48 | Master data accepts `NaN` and duplicate tax numbers | CORE-4 |
| 49 | Mixed languages, timestamp types and tax handling. P2P and H2R have no docs. | SAL-10, Rebuild |
