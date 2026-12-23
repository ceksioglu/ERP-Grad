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

## Status

Every Purchase to Pay step is built, and `Purchasing` is in `tests/complete-modules.txt`: each "Backend" PUR rule and CORE-3 has a tagged test, and every constraint in the `purchasing` schema has an error. No foundation file or schema file was changed. Purchasing's one migration, `0006-purchasing-credit-note-numbers-per-supplier.sql`, makes credit note numbers unique per supplier.

| Step | Endpoints | Rules |
|---|---|---|
| Purchase requisitions | `GET/POST /api/purchase-requisitions`, `GET /{id}`, `POST/DELETE /{id}/lines`, `POST /{id}/submit`, `/approve`, `/reject`, `/cancel` | PUR-1, PUR-3, CORE-6 |
| Shortages from P2M | `IRequisitionService` (`Features/Requisitions/RequisitionService.cs`): one SUBMITTED, HIGH priority requisition for the production department (URT) | MFG-23 |
| Purchase orders | `GET/POST /api/purchase-orders`, `POST /api/purchase-requisitions/{id}/purchase-orders`, `POST/PUT/DELETE /{id}/lines`, `POST /{id}/approve`, `/send`, `/cancel`, `/close` | CORE-3, PUR-1, PUR-2, PUR-3, PUR-17 |
| Goods receipts | `POST /api/purchase-orders/{id}/receipts`, `GET /api/goods-receipts`, `GET /{id}` | PUR-1, PUR-5 to PUR-8, CORE-7 |
| Supplier invoices | `GET/POST /api/supplier-invoices`, `POST /{id}/lines`, `/approve`, `/dispute`, `/resolve`, `/cancel` | PUR-9 to PUR-11, PUR-17 |
| Three-way match | `GET /api/supplier-invoices/{id}/three-way-match`; approval requires a full match | PUR-12 |
| Credit notes | `GET/POST /api/supplier-invoices/{id}/credit-notes`, `POST /{id}/credit-notes/{noteId}/reverse` | PUR-9, PUR-19 |
| Returns to suppliers | `POST /api/goods-receipts/{id}/lines/{lineId}/returns`, `GET /api/purchase-returns`, `GET /{id}` | PUR-18 |
| Payments and refunds | `GET/POST /api/supplier-payments`, `GET /{id}`, `POST /{id}/reverse` | PUR-13 to PUR-16, PUR-19 |

Statuses, priorities, payment types and payment methods go out with a label in the caller's language next to the code (`status` and `statusLabel`); the labels are in `Erp.Shared/Resources/Labels.resx` and `Labels.tr.resx`.

A return with `replacementExpected` lowers the order line's received quantity, so the replacement can be received. An order its last receipt closed reopens as `SENT`. An order closed by hand while lines were still open stays `CLOSED`: the buyer chose not to wait for more goods.

A requisition is `CLOSED` once every one of its lines is on an order that isn't cancelled. When one of its lines comes off its last live order, because that order is cancelled or the line is removed from a draft, the requisition is `APPROVED` again, so the line can be ordered. A line that still sits on a live order keeps it `CLOSED`. Reopening locks the requisition first, as ordering its lines does, so an order that closes it at the same moment can't leave it `CLOSED` with a line on no live order.

The three-way match counts returns a credit note has settled as no longer billed, on the receipt line as on the order line. So goods returned and credited before the invoice is approved don't hold up its approval.

**What an order line can be billed for (PUR-12).** Everything billed on the line by invoices that aren't cancelled, less returns a credit note has settled, can't exceed what the line's receipts kept (accepted minus returned). It's not compared with the ordered quantity: on a line that isn't fully delivered, that would let replacement goods be billed and paid twice. Approval checks this against every live invoice, so a replacement invoice is approved only once the return it replaces is credited. A failed match says `order line billed X vs kept Y`.

**The price tolerance (PUR-12, P-10).** A line passes the price check when its net amount differs from quantity × order price by no more than the lower of 1.00 TRY and 0.5% of that amount (`priceMatched` in the match). A larger difference is disputed, and the supplier corrects it with a corrected invoice or a credit note. There are no exchange rates, so on an order in another currency the amounts must be the same.

**The payment hold.** Before a payment, the same check runs, but only invoices someone approved count as billed. A replacement invoice that is only recorded doesn't hold up paying the approved original. Returned goods that aren't credited yet do: the original is paid again once the credit note is in (`invoice_order_line_overbilled`). The same happens after a credit note for returned goods is reversed. A return counts as credited only when a credit note covering its full value is linked to it, both the net and the VAT as they were billed on any invoice that isn't cancelled, approved or not (goods not billed yet count at the order price). When a receipt line was billed at several prices or VAT rates, each quantity counts at its own price and rate together: the credited invoice's lines first, then the order's other invoices, the cheapest with VAT first. Each billed quantity is counted once, whichever invoices the notes are on, and a new note covers what the earlier ones left, so returning everything takes a credit for everything billed. Amounts are rounded down to the cent per invoice line, then added up, so rounding never asks for more than was billed: a note for less is refused with `credit_note_below_returns` if it names the return, and can be recorded without it, so a partial credit never lifts the hold. A free line (price 0 on the order and the invoice) is owed nothing, so a returned free item never holds up a payment.

**Returns of goods the supplier hasn't billed in full.** The supplier owes a credit only for returned goods it billed. A return nobody billed needs no credit note and holds up no payment, as long as what's billed isn't more than what's kept.

- When some of the goods going back were billed and some weren't, record **two returns**. Name only the billed one on the credit note. The other stays uncredited, and what was kept can be billed later.
- A credit note settles whole returns. If one return holds both, a note that names it counts the billed goods first, at the billed price, and the rest at the order price with 20% VAT. That can be more than the invoice, and then no note can settle it. If nothing was paid or credited, cancel the invoice and record one for the goods that were kept.
- When all of a receipt line was billed at one price and VAT rate, goods an earlier note settled don't lower the billed quantity here. The minimum can then be lower by the price difference, which is within the tolerance, on goods nobody billed.

**Amounts.** Payments, allocations and credit notes take at most two decimals (`purchasing_amount_too_precise`), because the database would round a finer amount and leave the running totals off by a cent. A payment must be assigned to invoices in full (`payment_not_allocated`), because a payment never changes after it is recorded, so money left unassigned could never be applied. A refund must be assigned in full too (`refund_not_allocated`): it only pays back overpayments.

**Dates.** A supplier invoice can't be dated before its order (`supplier_invoice_before_order`, PUR-9), and a credit note can't be dated before its invoice (`credit_note_before_invoice`, PUR-19), as a receipt can't be dated before its order and a payment before its invoices. The same day is fine.

**Credit note numbers** are unique per supplier, as invoice numbers are (PUR-9): the same supplier credit note can't be recorded against two of its invoices (`credit_note_number_taken`). The unique key `(supplier_id, credit_note_no)` catches two at the same moment; `supplier_id` is copied from the invoice by a trigger. On a database that already has credit notes, the migration first checks for two notes of one supplier with the same number. If it finds any, it stops and changes nothing; [docs/credit-note-numbers-upgrade.md](docs/credit-note-numbers-upgrade.md) has the check to run before upgrading and how Accounting decides each case.

**Credit note reversals** are numbered with the original's number and `-R`. If the supplier already used that number on any of its credit notes, the reversal gets `-R2`, `-R3` and so on. Credit note numbers are up to 48 characters; a reversal number is at most 50 (the column), so when the suffix wouldn't fit, the end of the original number is cut to make room.

Every status change, receipt, invoice, credit note, return and payment needs an `Idempotency-Key`: a retry with the same key returns the first answer and posts nothing again.

### Code

| Folder | Contents |
|---|---|
| `Controllers/` | One controller per document; they only route |
| `Features/<Document>/` | The command records, their handlers and the `*Queries` class |
| `Features/Common/` | Document numbers (`PR-`, `PO-`, `GR-`, `PAY-YYYY-NNNN`, under an advisory lock), master data checks (CORE-3, PUR-1), invoice rounding |
| `Errors/PurchasingErrors.cs` | Error codes and the constraint catalogue; texts in `Resources/Messages.resx` and `Messages.tr.resx` |
| `Demo/p2p-demo.sh` | The whole cycle through the running API |
| `Demo/GoodsReceipts.html` | The goods receipt screen, at `/purchasing/goods-receipts` |
| `Demo/Screens/` | The other screens (below), their shared `purchasing.js` and `purchasing.css`, and their tests |

### Demo

With the API running on a database built with `--seed`:

```
src/Erp.Purchasing/Demo/p2p-demo.sh <password>   # the password you gave scripts/dev-secrets.sh
```

It raises a requisition for 10 HM-0002 boards, orders it from T-0002, receives 8 accepted and 2 rejected into DEPO-ANA (stock rises by 8 only), records and matches the invoice, approves and pays it.

### Screens

In Development only, with the API running, open **`/purchasing`** and sign in once as `purchasing` (or `admin`). Every screen uses the endpoints above.

| Screen | Path | What it does |
|---|---|---|
| Home | `/purchasing` | The flow, with a link to each screen |
| Requisitions | `/purchasing/requisitions` | Create a draft, add and remove lines, submit, approve, reject, cancel; order an approved one from a supplier |
| Purchase orders | `/purchasing/orders` | Create a draft, add, change and remove lines, approve, send, close, cancel; the order's receipts and invoices |
| Goods receipts | `/purchasing/goods-receipts` | Receive an approved or sent order (from #53) |
| Invoices and matching | `/purchasing/invoices` | Record an invoice from the received lines, add lines, see the three-way match per line and for every invoice on the order, approve, dispute, resolve, cancel; record and reverse credit notes |
| Returns | `/purchasing/returns` | Return accepted goods from a receipt line, with or without replacements; the list of returns and whether each is credited |
| Payments | `/purchasing/payments` | Pay or refund one or more invoices of a supplier; reverse a payment |

Every write sends an `Idempotency-Key` and is kept in sessionStorage, for the account that sent it, until its whole answer is read (20 s at most). If the answer is lost, stalls or is unclear (no answer, unreadable, 408 or 5xx), the form keeps the values that were sent and **Retry** sends them again with the same key, so it is saved once, also after a reload or signing in again as the same account. Once a write is saved, its confirmation stays even if the lists fail to reload, and **Refresh** only reads again. A late answer for an earlier choice or filter is ignored. Tests: `node --test src/Erp.Purchasing/Demo/Screens/Screens.test.mjs`.

### Documentation and report

- [p2p-data-dictionary.md](../../database/docs/p2p-data-dictionary.md): every P2P table and column, the shared tables it uses, the status flows, which endpoint writes each table, and where each PUR rule is enforced (constraint, trigger, backend file and test). Generated from the database by `database/docs/tools/gen_p2p_data_dictionary.py`, which stops with an error when the text and the database disagree.
- [Weekly purchasing report](../../database/reports/p2p/README.md): a read-only query showing, per order, what was ordered, received, rejected, invoiced, matched, paid that week and still owed. `WeeklyReportTests` checks it against the API.

## Next steps

- **Integration (by 19 December):** open a pull request from `cycle/p2p` into `main`. Manufacturing's MFG-23 command now reaches the real `IRequisitionService` instead of the stand-in; its owner may want an end-to-end test from a production plan.
- **Supplier price lists:** `purchasing.item_supplier` is read only for now (sample data). An endpoint to maintain it would let orders default prices for new items.
- **Reports:** the goods receipt report (`database/reports/p2p/goods-receipts.sql`) is also served by `GET /api/goods-receipts/report`; the weekly report above is SQL only. Supplier balances, or the weekly report itself, can become query endpoints; backend-rules.md warns not to copy the old `v_po_fulfillment_status` query.
- **backend-rules.md:** the "Where enforced" column of the PUR rows predates the module and still says "Missing" for rules enforced now. The current state is in the P2P data dictionary. The file is shared, so the update is proposed to ceksioglu rather than made here.
- **Frontend:** every Purchasing screen is in Development under `/purchasing` (see Screens above); [Demo/REHEARSAL.md](Demo/REHEARSAL.md) is the demo script. Next: Turkish labels (the API already sends `statusLabel` in the caller's language).
