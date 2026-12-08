# Erp.Purchasing: Purchase to Pay

Owner: **ziyad-21**. Schema: `purchasing`. Writes need `ErpPolicies.WritePurchasing` (Purchasing or Admin).

This folder is yours, with `tests/Erp.IntegrationTests/Purchasing/`. Don't change files outside them: [backend-guide.md, section 0](../../docs/backend-guide.md#0-your-module-and-the-foundation) says what's yours and what to do when you need something else.

## Start

1. Work from `cycle/p2p`: branch each feature from it and open a pull request into it (guide, section 0).
2. Read [docs/backend-guide.md](../../docs/backend-guide.md) and the Purchase to Pay section of [backend-rules.md](../../database/docs/backend-rules.md).
3. In `Data/tables.txt`, list `schema purchasing` and the shared tables you read (`table core.supplier`, `table core.item`, `table core.department`, …), then run `scripts/scaffold.sh Purchasing`.
4. Register your context, errors, handlers, queries and `IRequisitionService` in `PurchasingModule.AddServices` (guide, section 2).

## Contracts

| | Contract | What for |
|---|---|---|
| You build | `IRequisitionService` | MFG-23: P2M turns a production plan's material shortages into one purchase requisition, linked by `production_plan_id`. You choose its number, department, priority and status. Register `services.AddScoped<IRequisitionService, RequisitionService>()`; until then P2M uses the stand-in. |
| You call | `IStockPosting` | Goods receipts (`Receipt`) and returns to suppliers (`PurchaseReturn`). The receipt line or return row goes in the same command (INV-2), with the movement's date (INV-3). |
| You call | `IPostingRules` | CORE-7 (no posting dates in the future) and CORE-6 (whole quantities) on order lines, invoices and payments that post no stock |

Suppliers are master data: Purchasing and Admin manage them through `/api/suppliers`, so you don't write `core.supplier` yourself.

Supplier invoices, their approval, payments and the three-way match are built in this module, not in the database. The SQL functions in the closed pull requests #12 and #14 (branches `feat/p2p-supplier-invoice-match` and `feat/p2p-supplier-settlement`) show the rules, for reference only.

## Rules you test

Every "Backend" rule starting with PUR, plus CORE-3: a new order refuses an inactive supplier. The rule-coverage table in each CI run's summary lists the ones still without a test. When none are left, add `Purchasing` to `tests/complete-modules.txt` in your final pull request.
