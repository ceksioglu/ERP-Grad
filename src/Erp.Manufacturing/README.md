# Erp.Manufacturing: Plan to Manufacture

Owner: **ceksioglu**. Schemas: `engineering`, `planning`, `production`. Writes need `ErpPolicies.WriteManufacturing` (Production or Admin); anyone signed in reads.

Every "Backend" rule starting with MFG has a tagged test in `tests/Erp.IntegrationTests/Manufacturing/`, and `Manufacturing` is in `tests/complete-modules.txt`.

## The cycle

| Step | Endpoints | Rules |
|---|---|---|
| Engineering | `/api/boms` (drafts, lines, revisions, approve, obsolete), `/api/work-centers`, `/api/routings` (drafts, operations, revisions, approve, obsolete) | MFG-1 to MFG-4 |
| Planning | `/api/production-plans` (drafts, lines for stock or customer orders, `GET .../requirements`, approve, close); `GET /api/production-plans/order-lines`: confirmed customer order lines with quantity left to plan and to ship, for the plan line form | MFG-5 to MFG-8, MFG-23 |
| Production | `/api/production-orders` (create from an approved plan line, release, start, complete, cancel, operations, `PUT .../responsible`), `.../material-issues`, `.../material-returns`, `.../receipts`; `/api/item-units` | MFG-9 to MFG-21 |
| Reports | `GET /api/production-receipts`, `GET /api/production-orders/late`, `GET /api/weekly-production` | |

- Only drafts of BOMs, routings and plans change; approved ones get a new revision, or a new plan.
- Approving a plan works out its requirements through every BOM level, adds lines for the sub-assemblies it's short of, saves the stock it saw, and asks Purchasing for one requisition for what it has to buy. What the plan itself makes of a part counts only for days after it's finished, so late production doesn't hide a shortage, and short parts are made or bought for the first day they're short. A short part that can't be made, because it has no approved routing, no BOM in effect on the day production would have to start, or would have to start before the plan period, is bought if it can be.
- An approved plan keeps the BOMs it was planned with: one isn't ended or retired while a plan line made with it has quantity left to order (MFG-9). A plan rounds each line's material up as one production order for it would, and a line's later orders take what's left of what all of them need together, so its orders don't need more than the plan bought (MFG-15). The exception is an order that needs less than one unit of a material, or less than 0.001 where the unit has fractions: it still requires that much. At 0.3 panels a table, 20 tables need 6 panels, but 20 orders for one table each require 20. The order's page shows how much more the line's orders require so far than one order for the same quantity would. A later order can take less and make up for it; if none does, the plan didn't buy the extra. That's about what the orders require, not what was used: an order completed short can have been issued more material than the goods it made needed. A completed order counts as needing only what it received, so what it used beyond that isn't in the plan's figures and has to come from stock or be bought separately.
- Production orders take their BOM and routing from the plan line's item, and lock what they use. They're dated inside the plan's period, on days the BOM the plan line was planned with is in effect (MFG-12). Material can be issued once an order is released, and the order then starts no later than the first issue (MFG-14). Operations follow the routing: each starts once the one before it has started, and completes once it has completed.
- Receipts are limited by the material issued by their day, and returns can't take back what received goods used (MFG-18). A completed order takes receipts dated no later than its finish, and none once its plan is closed; it can't finish before its last receipt.
- Closing a plan gives back to the customer order lines what its orders didn't make (MFG-8), so another plan can cover it, and withdraws its purchase requisition if Purchasing hasn't approved it yet (MFG-23). One it has approved stays open, and one it has ordered keeps its purchase orders: the plan's page says so for both. Serialized goods get a serial number per unit when they're received (MFG-19).
- Each report is a SQL file in [database/reports/p2m](../../database/reports/p2m/README.md) that psql runs, and the API runs the same file, so the two can't disagree. Anyone signed in reads them, a page at a time.
  - `GET /api/production-receipts`: every receipt, by day, order, item or location, with how much of its order had been received by then and what remained. Serial numbers belong to the order, not to one receipt: `GET /api/item-units?productionOrderId=…` lists them.
  - `GET /api/production-orders/late`: orders that are OVERDUE (planned, released or in progress past their planned finish) or FINISHED_LATE (completed after it), with how many days late, most first.
  - `GET /api/weekly-production?weekStart=`: for a week from Monday, what orders planned to finish that week next to what was received that week, per item.

## Contracts

| | Contract | What for |
|---|---|---|
| P2M builds | `IItemUnits` | SAL-16, for **Sales**: call `MarkShippedAsync(shipmentId, itemId, serialNumbers)` in the command that posts a shipment, after the shipment row is saved. Call it for every item: one without serial numbers takes an empty list. The list has one serial number for each unit, and each unit must be in stock at the shipment's location. When you reverse a shipment's stock movement, call `UndoShipmentAsync(shipmentId)`. When a customer sends units back, call `MarkReturnedAsync(returnId, serialNumbers)` after the return row is saved: each unit must have been shipped on that order line. `GET /api/item-units?orderLineId=…` lists the ones the customer still has. `GET /api/item-units?itemId=…&locationId=…` lists the units that can be shipped from a location. INV-9, for **Inventory**: transfers move units with `MoveAsync` and `UndoMoveAsync`. |
| P2M builds | `IProductionOrderQueries` | HR-7, for **HR**: `OpenOrdersForAsync(employeeId)` lists the employee's unfinished production orders. Refuse the leave while it returns any; Production hands them over with `PUT /api/production-orders/{id}/responsible`. |
| P2M calls | `ISalesPlanning` | MFG-8: a plan line for a customer order adds to (or gives back) the order line's planned quantity, as soon as it's added to a draft. |
| P2M calls | `IRequisitionService` | MFG-23: plan approval creates one requisition for the plan's purchasable shortages, and closing the plan withdraws it if it's still `DRAFT` or `SUBMITTED`. An approved or ordered one stays. |
| P2M calls | `IStockPosting` | Material issues and returns (`ProdIssue`, `ProdReturn`) and receipts (`ProdReceipt`), each with its `material_movement` or `production_receipt` row. |

P2M reads `sales.sales_order`, `sales.sales_order_line` (MFG-6, MFG-7), `inventory.stock_balance` (plan stock snapshots), `inventory.stock_movement` (MFG-18 and the receipt report), and `inventory.stock_location` and `core.employee` (the report), and never writes them.
