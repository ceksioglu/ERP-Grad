# Business Rules for the Backend

The database is being rebuilt around a shared `core` schema, and most PL/pgSQL functions and reporting views are being removed. This document records every rule they enforce, so the backend can take over without losing any. It also lists the rules that the 4 December 2026 review found missing.

The original code and its test files are in git at commit `0e92969`.

Changes that are proposed but not agreed yet are in [rule-proposals.md](rule-proposals.md).

## How to Read the Tables

**Today** names the function or constraint that enforces the rule now. "Missing" means nothing enforces it yet.

**After rebuild** says where the rule will live:

| Value | Meaning |
| --- | --- |
| Constraint | A foreign key, check, unique or exclusion constraint. Always enforced. |
| DB function | One of the two functions that stay: the stock balance update, and the block on changing posted records. |
| Backend | The backend must enforce it. Nothing in the database will. |
| Constraint + backend | The database enforces a limit on a stored total. The backend must update that total in the same transaction as the document. |
| Not in this release | Left out on purpose. See [Left out of this release](#left-out-of-this-release). |

**Must be rejected** lists the existing test cases by name, from `o2c-business-cases.sql` and `p2m-business-cases.sql` unless stated otherwise. Use them as acceptance tests.

## Left out of this release

Decided on 22 December 2026, to finish by the deadline. The database already has the salary table.

| What | Rule | Now | Before it can be built |
| --- | --- | --- | --- |
| Salaries | CORE-8 | `hr.salary` has sample rows only. No API or screen reads or writes it, so nobody can see a salary through the app. | An API that allows only the roles in `ErpPolicies.ReadSalaries`, HR and Admin, with a test tagged CORE-8. Then CORE-8 goes back to "Backend". |

## Rules for Every Backend Write

1. **Use one transaction** for a document, its stock movement and the running totals it changes.
2. **Lock before checking.** Lock the parent row (`SELECT ... FOR UPDATE`), then check, then write. Without the lock, two users can both pass the same check.
3. **Change running totals in SQL**, for example `SET paid_amount = paid_amount + 100`. Never write back a value calculated earlier in the backend.
4. **Correct mistakes with a reversing record.** Never edit or delete a posted one.
5. **Post stock movements in order of location, then item.** Otherwise two transactions can block each other. PostgreSQL then cancels one, and the backend must retry it.
6. **Use the constraint name to choose the error message.** For example, `stock_not_negative` means there isn't enough stock, and `posted_records_are_final` means someone tried to change a posted record.
7. **Save only the columns that changed.** Updating every column of an issued invoice, receipt or payment is rejected, even if the values are the same. In EF Core, avoid `DbContext.Update` for these.
8. **Check running totals in your tests.** `database/tests/consistency-checks.sql` lists every total that doesn't match its documents, and every stock movement without one.

## Shared Master Data

| ID | Rule | Today | After rebuild | Must be rejected |
| --- | --- | --- | --- | --- |
| CORE-1 | An item has at least one role: purchasable, manufacturable, consumable or sellable. A sellable item has a list price. | `item_has_role`, `sellable_has_price` | Constraint | |
| CORE-2 | Whoever creates or records a document must be an active employee. Check again if that person is changed. | `sales.require_active_order_creator`, for new sales orders only | Backend | `h2r-o2c-integration-test.sql`: new sale by an inactive employee |
| CORE-3 | New orders can't use an inactive customer or supplier. | Missing | Backend | |
| CORE-4 | Tax numbers are unique. Amounts and quantities can't be `NaN`. | `NaN` checks on transactions only | Constraint | |
| CORE-5 | An item's unit of measure can't change once it has stock or transactions. | Missing | Backend | |
| CORE-6 | Items counted in pieces can't have fractional quantities, and neither can items with serial numbers, whatever their unit. | Missing | Backend, using `core.unit_of_measure.allows_fractions` and `core.item.is_serialized` | |
| CORE-7 | Posting dates (receipts, shipments, payments, stock counts) can't be in the future, nor on or before the closed-period date. Only an Admin sets that date, only before today, and only forward; it's empty until first set. Planned and due dates can be anything. | Missing | Backend: `IPostingRules`, with the closed-period date in `core.closed_period` | |
| CORE-8 | Only authorized roles can read salaries. | Not needed yet: no part of the app reads or writes salaries | Not in this release | |
| CORE-9 | At least one Admin can always sign in: an account with the Admin role that no Admin has locked, whose employee is active. Locking an account, changing its roles or making its employee inactive can't take the last one away. A lockout after wrong passwords ends by itself, so that account still counts. | Missing | Backend | |
| CORE-10 | When a former employee is rehired, their old account stays locked until an Admin unlocks it, so nobody gets their earlier roles back without an Admin deciding it. Coming back from leave or suspension doesn't lock it. | Missing | Backend | |
| CORE-11 | A serial-numbered item is made, not bought: it can't be purchasable, because only a production receipt gives each unit its serial number. Whether an item has serial numbers can't change once it has stock or transactions. Stock counts and their adjustments leave serial-numbered items alone. | Missing | Constraint `serialized_not_purchasable` for not purchasable. Backend for the rest. | |

## Inventory

| ID | Rule | Today | After rebuild | Must be rejected |
| --- | --- | --- | --- | --- |
| INV-1 | Movement quantities are positive. The movement type decides whether stock goes in or out. | Check constraint, `inventory.signed_quantity` | Constraint, with direction stored in the movement type table | Receipt of zero units |
| INV-2 | Every movement belongs to exactly one source document, and each document line posts only once. | `inventory_movement_source_check`, unique keys | Constraint for posting once, and for the movement type each document uses. Backend for movements without a document. | Issue without order line; Receipt with order line; Receipt without source document; Duplicate receipt line; Production receipt movement without source document; Production receipt posted twice |
| INV-3 | A movement has the same type, item, quantity, location, date and employee as its source document. A shipment posts `SALE_ISSUE`, a goods receipt `RECEIPT`, and so on. | `inventory.apply_movement`, `production.validate_production_movement` | Constraint for type, item, quantity and location. Backend for the rest. | |
| INV-4 | Stock at a location can't go negative. | `inventory.apply_movement` | DB function | Insufficient stock; Issue from a location without stock; Ship a second table that was never produced; `o2c-demo.sql`: issue without stock |
| INV-5 | Backdated movements can't make stock negative on any earlier date. | `inventory.apply_movement` | Backend | Issue dated before receipt; Backdated issue breaks later stock; Backdated issue before opening stock; Ship before the table was produced |
| INV-6 | Posted movements can't be changed, deleted or truncated. | `sales.guard_posted_record` | DB function | Posted movement deletion |
| INV-7 | Balances change only through movements. | `inventory.stock_balance` is a view | DB function | Direct modification of stock balance |
| INV-8 | Transfers, adjustments, returns and reversals are posted as their own movement types. A transfer posts one movement out and one in. | Missing | Constraint for matching items and quantities, for the direction (`REVERSAL_OUT` undoes stock in, `REVERSAL_IN` undoes stock out), and for reversing a movement only once. A reversal can't itself be reversed, so post a new movement. A transfer's movements must be `TRANSFER_OUT` and `TRANSFER_IN`. | |
| INV-9 | Each unit of a serial-numbered item in stock has one location, and its stock moves only with its serial number named: a production receipt places it, a transfer moves it, a shipment takes it away, a customer return brings it back, and reversing a receipt, transfer or shipment puts the same units back. A unit can't leave before the day it came. A unit whose location was never recorded can't be shipped or moved until somebody records it. A serial-numbered item can't be a material, because issues don't name units. | Missing | Constraint for the location, its day and the units of a transfer or return. Backend for the rest: `IItemUnits`, and three checks before every commit: a shipment has one serial number for each unit it took, and none once it's reversed; a customer return has one for each unit it brought back; and a location never has more serial numbers than stock. | |

## Order to Cash (`sales`)

| ID | Rule | Today | After rebuild | Must be rejected |
| --- | --- | --- | --- | --- |
| SAL-1 | An order starts as a draft and needs at least one line to be confirmed. | `sales.guard_order` | Backend | Direct confirmed insert; Empty order confirmation |
| SAL-2 | A confirmed order cannot be edited or deleted. It may be cancelled only when net unreversed shipped quantity is zero, no billing history exists, and no linked production blocks cancellation (P-6). Reversed unbilled shipments remain in the audit trail. | Backend cancellation command and advisory GET; order row is locked for the command, while new linked planning takes a shared lock. | Backend | Confirmed header change/deletion; live shipment or billing history; open production plan or a closed plan with receipts/unfinished orders; second cancellation; unauthorized cancellation; racing new production link or shipment |
| SAL-3 | Lines can be added, changed or deleted only on a draft, and can't move to another order. | `sales.guard_order_line` | Backend | Confirmed line change; Move line to another order |
| SAL-4 | Ordered items are active and sellable. | `sales.guard_order_line` | Backend | Non-sellable item; Inactive item |
| SAL-5 | Line numbers are positive and unique in the order, quantities are positive and prices aren't negative. Currency is a three-letter code. | Check and unique constraints | Constraint | Repeated line number; Zero line number; Zero line quantity; Negative unit price; Invalid currency format |
| SAL-6 | Shipping needs a confirmed order dated on or before the shipping date. | `sales.lock_confirmed_order` | Backend | Draft stock issue; Issue before order |
| SAL-7 | The shipped item is the ordered item. | Composite foreign key | Constraint | Issue mismatched item |
| SAL-8 | The shipped quantity can't exceed the ordered quantity. | `inventory.apply_movement` | Constraint + backend | Issue above ordered quantity; `o2c-demo.sql`: more units than ordered |
| SAL-9 | An invoice bills only goods that have shipped, and the same goods can't be billed twice. An order can have several invoices. The invoice date can't be before the order date or the shipments it bills. | `sales.prepare_invoice` allowed one invoice per fully shipped order | Constraint + backend. Backend for the dates. | Invoice before full shipment (now: billing more than was shipped) |
| SAL-10 | Prices exclude tax. The invoice subtotal is the sum of `ROUND(quantity * unit_price, 2)` per invoice line. Tax is `ROUND(line amount * tax_rate / 100, 2)` per line, added up. Ignore any totals sent by the caller. | `sales.prepare_invoice`. Tax is missing. | Backend | |
| SAL-11 | The due date is on or after the issue date. A free order can have an invoice for zero. | Check constraint. Zero totals are blocked today. | Constraint | Invoice due before issue date |
| SAL-12 | A payment is positive, belongs to an existing invoice and isn't dated before it. | `sales.guard_payment`, constraints | Constraint. Backend for the date. | Payment without invoice; Payment dated before invoice; Zero payment |
| SAL-13 | Payments can't exceed the invoice total. | `sales.guard_payment` | Constraint + backend | Overpayment by one cent; `o2c-demo.sql`: overpayment |
| SAL-14 | Payments, shipments, returns and credit notes can't be changed, deleted or truncated. Reversing a payment adds a row for the same amount and lowers the invoice's paid amount. | `sales.guard_posted_record`, except truncate | DB function. Backend for the paid amount. | Posted payment change |
| SAL-15 | An issued invoice cannot be edited or deleted. A fully credited invoice with no effective collections, refunds or stock returns can be cancelled while its original posting period remains open; its billed quantities become available for replacement. A financial credit can be reversed once with a matching append-only record unless it covers a stock return, would leave an unsupported refund, or would leave the returned goods undercredited in net or VAT. No automatic cash or stock movement occurs. | `sales.guard_posted_record`, `cancelled_invoice_is_credited`, unique credit reversals, and Sales command handlers | DB function, constraint and backend | Posted invoice change; uncredited, paid, or returned invoice cancellation; reversing a returned or already reversed credit |
| SAL-16 | Shipping a serialized item marks its unit as shipped and links it to the shipment. A return names the units that come back, each shipped on that order line and not returned yet. | Missing | Constraint for the link. Backend for updating the unit. | |
| SAL-17 | Returned goods are covered by a credit note for the same order, and can't exceed what was shipped. Cap the return credit at the remaining invoice net and VAT separately after earlier credits; zero-value return notes keep a stock audit link. Before the invoice exists, reverse the shipment's movement instead. | Missing | Constraint + backend | |
| SAL-18 | Credit notes for an invoice can't exceed its total. | Missing | Constraint + backend | |
| SAL-19 | A refund cannot exceed the current overpayment. Its recording can be reversed once with a same-invoice, same-type, same-amount ledger entry in an open period, restoring only refund headroom. New payments cannot exceed the balance due: total - credited - paid + refunded. | Refunded amount constraint and backend handlers | Constraint + backend | Excess refund; duplicate, cross-invoice, non-refund or closed-period refund reversal |

## Plan to Manufacture (`engineering`, `planning`, `production`)

| ID | Rule | Today | After rebuild | Must be rejected |
| --- | --- | --- | --- | --- |
| MFG-1 | BOMs, routings, plan lines and production orders are for manufacturable items. Components are consumable. Only serialized items have serial numbers. | `engineering.assert_item_role` | Backend | Plan line for a non-manufacturable item |
| MFG-2 | No item can be a component of itself at any depth. Check when a line is added or changed, and when the BOM's own item changes. Allow one BOM change at a time during the check. | `engineering.assert_bom_acyclic`, for lines only | Backend | BOM lists its own parent; BOM cycle legs -> seat -> legs; BOM cycle three levels deep (table -> legs -> seat -> table) |
| MFG-3 | An approved BOM has an approver, and approved BOMs for one item can't overlap in time. | Check constraint. Overlap is missing. | Constraint | |
| MFG-4 | An approved BOM can't be edited. Create a new revision. | Missing | Backend | |
| MFG-5 | Plan lines stay inside the plan period, including when the period changes. A sub-assembly that approval would have to start making before the period is bought instead, if it can be. | `planning.guard_plan_line`, `planning.guard_plan_period` | Backend | Plan line outside plan period; Plan period shrunk below its lines |
| MFG-6 | A plan line for a customer order has the same item as the order line. | Composite foreign key | Constraint | Plan line item differs from sales order line item |
| MFG-7 | That customer order is confirmed and dated on or before the planned start. | `planning.guard_plan_line` | Backend | Plan line for a draft sales order; Plan line starts before the order date |
| MFG-8 | The quantity planned for an order line can't exceed the quantity ordered, and what plans still have to make for it can't exceed what's left to ship: checked when planning more for it and when approving the plan. Closing a plan gives back to each order line what its plan lines planned but their production orders didn't receive. | `planning.guard_plan_line` | Constraint + backend | Plan line above ordered quantity; Plan line for goods already shipped |
| MFG-9 | A production order is created with the item's approved routing and a BOM that is approved and in effect on the planned start. Check the BOM again if it changes: it isn't ended or retired while an unfinished production order needs it, or while an approved plan's line planned with it has quantity left to order. The routing can be replaced or retired, because the order keeps the operations it copied. | `production.guard_production_order` | Backend | Production order with a draft BOM |
| MFG-10 | Production orders that aren't cancelled can't exceed the plan line quantity, counting a completed order at what it received, and the line can't be cut below them. Completing an order short gives the rest back to its plan line. | `production.guard_production_order`, for orders only | Constraint + backend | Production orders above plan line quantity |
| MFG-11 | Components and operations come from the order's own BOM and routing. | Composite foreign keys | Constraint | Operation from another item routing; Component not in the order BOM; Switch BOM of an order that has components |
| MFG-12 | Production starts only from an approved plan. A production order's dates are inside the plan's period, and the BOM in effect on its start is the one in effect on its plan line's start, so it uses the material the plan was planned with. | Missing | Backend | |
| MFG-13 | Status changes follow a fixed order, and completed orders can't be reopened. Starting needs a start date and completing needs a finish date, which isn't before the order's last receipt. | Check constraints for dates. The order is missing. | Constraint for dates. Backend for the order. | |
| MFG-14 | Materials are issued only to released or in-progress orders, and not before the order's actual start once it has one. | `production.post_material_issue`. The date check is missing. | Backend | Issue to a planned (not released) order; Issue to a completed order |
| MFG-15 | Issued material can't exceed the required quantity. The required quantity comes from the BOM and can't be raised by hand. | `production.post_material_issue`. The second part is missing. | Constraint + backend | Issue above required quantity |
| MFG-16 | Goods are received only from in-progress or completed orders, not before the actual start, and from a completed order not after it finished. Once its plan is closed, an order takes no more receipts. | `production.post_production_receipt` | Backend | Receipt from a not-started order; Receipt before order start |
| MFG-17 | Received goods can't exceed the planned quantity, and the planned quantity can't be cut below what was received. | `production.post_production_receipt`, for receipts only | Constraint + backend | Receipt above planned quantity |
| MFG-18 | Materials must be issued before finished goods are received. | Missing | Backend | |
| MFG-19 | A receipt of a serial-numbered item lists exactly one serial number per unit received. | `production.guard_item_unit` | Backend | More serial numbers than units received |
| MFG-20 | Posted issues and receipts can't be changed or deleted. | `sales.guard_posted_record` | DB function | Posted material issue changed; Posted production receipt deleted |
| MFG-21 | Cancelling an order returns its unused materials to stock. | Missing | Backend, using `PROD_RETURN` movements. Set `movement_type = 'PROD_RETURN'` on the material movement too: it defaults to `PROD_ISSUE`. | |
| MFG-22 | Quantities are positive and can't be `NaN`. | Check constraints | Constraint | NaN planned quantity; NaN issue quantity; NaN receipt quantity |
| MFG-23 | Material shortages create purchase requisitions, linked by `production_plan_id`. Closing the plan cancels its requisition if Purchasing hasn't approved it yet. | Missing | Constraint for the link. Backend for creating and withdrawing them. | |

## Purchase to Pay (`purchasing`)

The current P2P script doesn't install, so none of its rules are active yet. It has no test cases.

| ID | Rule | Today | After rebuild |
| --- | --- | --- | --- |
| PUR-1 | Requested and ordered items are active and purchasable. Received items too. | `purchasing.guard_po_line`, `inventory.post_goods_receipt_line`. Requisitions are missing. | Backend |
| PUR-2 | An order line has the same item as its requisition line. | Missing | Constraint |
| PUR-3 | Approved requisitions and orders have an approver. | Check constraint, for requisitions only | Constraint |
| PUR-4 | A receipt takes its supplier from its order, and its lines belong to that order. Record it after inspection, because it can't be changed afterwards. | Missing | Constraint |
| PUR-5 | Goods are received only on open orders, and not before the order date. | Missing | Backend |
| PUR-6 | The received quantity is accepted plus rejected, so it isn't stored. Rejections need a reason. | Check constraints | Constraint |
| PUR-7 | The accepted quantity can't exceed the ordered quantity. | Missing | Constraint + backend |
| PUR-8 | Each receipt line with accepted goods posts one stock movement, for the accepted quantity only. | `inventory.post_goods_receipt_line`, for O2C receipts only | Constraint |
| PUR-9 | An invoice has the same supplier and currency as its order, and each supplier's invoice numbers are unique among its invoices that aren't cancelled. | Unique key. The rest is missing. | Constraint |
| PUR-10 | Invoice totals equal the sum of the lines plus tax. | Missing | Backend |
| PUR-11 | Each invoice line bills one receipt line, and the billed quantity can't exceed the accepted quantity. If the invoice arrives before the goods, record it without lines and add them later. | Missing | Constraint + backend |
| PUR-12 | Three-way matching compares the stored order, receipt and invoice. Nobody types in the figures. An invoice line passes the price check when its net amount differs from quantity × order price by no more than the lower of 1.00 TRY and 0.5% of that amount, or when the invoice's credit notes take off everything its lines billed above that, and the VAT on it. Payments check it again, in case the credit note was reversed. | Missing | Backend |
| PUR-13 | Only approved invoices can be paid, and disputed ones can't. | Missing | Constraint for the approver. Backend for disputes. |
| PUR-14 | A payment has the same supplier and currency as the invoices it pays, and isn't dated before them. | `purchasing.guard_payment_allocation`, for the date only | Constraint. Backend for the date. |
| PUR-15 | Payments can't exceed the invoice total, and the amounts assigned to invoices can't exceed the payment. | `purchasing.guard_payment_allocation`, unsafe with simultaneous payments | Constraint + backend |
| PUR-16 | Payments can't be changed or deleted. Reversing one reduces the invoice's paid amount. | Missing | DB function. Backend for reversals. |
| PUR-17 | Received orders and approved invoices can't be edited. Invoices can't be deleted, so cancel them instead. Invoice lines can be added, but not changed or deleted. | Missing | DB function for invoices: until approval only the header can be corrected, and afterwards only its running totals and status. Backend for orders. |
| PUR-18 | Only accepted goods can be returned to the supplier, up to the accepted quantity. If a replacement is coming, also lower the order line's received quantity. | Missing | Constraint + backend |
| PUR-19 | Supplier credit notes can't exceed the invoice total, and supplier refunds can't exceed what we overpaid. New payments can't exceed the balance due: total - credited - paid + refunded. | Missing | Constraint + backend. Backend for payments after a credit note. |

## Hire to Retire (`hr`)

| ID | Rule | Today | After rebuild | Must be rejected |
| --- | --- | --- | --- | --- |
| HR-1 | An employee has one open department assignment, and periods can't overlap. | Unique index. Overlap is missing. | Constraint | |
| HR-2 | Assigning needs an active employee and department, on a date inside the employment period and not in the future. | `hr.assign_employee` | Backend | |
| HR-3 | A transfer ends the current assignment the day before the new one starts, so the new start must be later than the current one. | `hr.assign_employee` | Backend | `h2r-tests.sql`: same-day transfer |
| HR-4 | Leaving ends the employment period and the assignment, sets its status to `TERMINATED` or `RETIRED`, and deactivates the employee, in one step, on a date that isn't in the future. Documents they created keep their name. | `hr.separate_employee` | Backend. Foreign keys keep the documents. | |
| HR-5 | Employees can leave on the day they started or transferred, and with no open assignment. The leaving date can't be before their last recorded transaction. | Missing | Backend | |
| HR-6 | Former employees can be assigned again only after being rehired, which starts a new employment period. | `hr.assign_employee` blocks them permanently | Constraint for the periods. Backend for rehiring. | `h2r-tests.sql`: assigning a separated employee |
| HR-7 | Open work, such as production orders, is handed over before an employee leaves. | Missing | Backend | |
| HR-8 | Employees are deactivated only through HR-4 or HR-9, and a department with staff can't be closed. | Missing | Backend | |
| HR-9 | Employees on leave or suspended keep their assignment but are inactive, so they can't create documents. | `hr.sync_employee_activity` (main, PR #5) | Backend | |
| HR-10 | A supervisor is a different employee whose assignment covers the start date. No one can be their own supervisor, directly or through others. The same goes for parent departments. | `hr.assign_position` (main, PR #5), for direct cases | Constraint for direct cases. Backend for the rest. | |

## Calculations Currently in SQL

### Planning and production

| Value | Formula |
| --- | --- |
| Material needed per plan line | `planned_quantity * quantity_per * (1 + scrap_percent / 100) / base_quantity`, rounded up: to whole units, or to 3 decimals where the unit has fractions. That's what one production order for the whole line requires. Uses the approved BOM in effect on the planned start, which is also the needed-by date. |
| Material required per production order | The same formula and rounding, using the order's own BOM. Later orders of the same plan line take what's left of the need of all its orders together, so splitting a line doesn't need more than the plan bought: 20 tables at 1.05 panels need 21, as 11 and then 10. A completed order counts at what it received. An order never requires less than its own need rounded down, or than one unit (0.001 where the unit has fractions). So orders that each need less than that can require more together than the plan bought: 20 tables at 0.3 panels need 6, but 20 orders for one table each require 20. The order's page shows how much more the line's orders require so far than one order for the same quantity would. A later order can take less and make up for it: 7 tables need 3, and orders for 1, 1 and 5 require 3. What isn't made up has to come from stock or be bought separately. |
| Operation minutes | Setup minutes are copied from the routing. Run minutes are `run_minutes_per_unit * planned_quantity`. |
| Stock used for planning | The total on hand across all locations, less what other approved plans and their unfinished production orders still need of it and haven't been issued. A plan that makes some of what it needs for stock claims only the rest; what it makes for a customer order doesn't lower its claim. Saved once per plan and item, with the claim. Open purchase orders aren't counted. |

### Reporting views being removed

| View | What it shows |
| --- | --- |
| `inventory.stock_balance` | Stock in minus stock out, per location and item. Becomes a table. |
| `sales.customer_invoice_balance` | Invoice total, paid amount, and total minus paid. |
| `purchasing.supplier_invoice_balance` | The same for suppliers: `PAID` when fully paid, `PARTIALLY_PAID` when above zero, otherwise `UNPAID`. |
| `purchasing.v_po_fulfillment_status` | Received, rejected, billed and pending quantity per order line. Don't copy its query: it double-counts lines with several receipts or invoices. |
| `purchasing.v_three_way_match_audit` | Quantity variance is billed minus accepted. Price variance is invoice price minus order price. Amount variance is billed value minus accepted value at the order price. |
| `planning.material_requirement_net` | Per plan and component: total needed minus stock on hand, never below zero, and the earliest needed-by date. |
| `hr.current_employee_assignment` | Active employees with their open assignment. |

## Code Names

Codes change to English. The frontend shows the Turkish labels.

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

## Review Issues

These are the 49 issues from the 4 December 2026 review and the rules that resolve them. "Rebuild" means the new schema or install scripts fix it without a business rule.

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
| 37 | Original gap: no order cancellation, returns or stock corrections; cancellation now guarded under SAL-2/P-6 (see rule above). | SAL-2, SAL-17, SAL-18, SAL-19, INV-8 |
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
