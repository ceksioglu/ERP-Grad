# Rule Changes We Discussed

The audits of Purchase to Pay and Plan to Manufacture on 19 December 2026 found places where the business rules were missing something. The team decided on each proposal between 19 and 23 December. This page records what the problem was, what we decided and why.

[backend-rules.md](backend-rules.md) has the rules in force. Where the two differ, that file is right.

## Summary

| # | Proposal | Rules | Owner | Result |
| --- | --- | --- | --- | --- |
| P-1 | A completed production order counts what it received on its plan line | MFG-10 | P2M | Built (#96) |
| P-2 | Extra scrap can be issued, with a reason | MFG-15, MFG-18 | P2M | Decided against for now |
| P-3 | A new routing can be approved while orders use the old one | MFG-9 | P2M | Built (#96), the simpler option |
| P-4 | Planning counts stock once in total, not once per plan | Calculations, MFG-23 | P2M | Built (#96) |
| P-5 | Posted receipts and shipments can be reversed while nothing depends on them | Rule 4, PUR-4, MFG-20, SAL-14 | Each cycle, Inventory | Not in this release, except shipments |
| P-6 | A sales order with production behind it can't be cancelled | SAL-2, MFG-7, MFG-8 | O2C, P2M | Built (#116) |
| P-7 | Serial-numbered items are covered from start to end | CORE-11, INV-9, MFG-19, SAL-16, SAL-17 | Core, O2C, P2M | Built (#103, #124, #130) |
| P-8 | Whoever approves a document isn't the one who created it | PUR-3, MFG-3 | P2P, P2M | Not in this release |
| P-9 | Postings can't be dated into a closed period | CORE-7 | Foundation | Built (#97, screen #110) |
| P-10 | Supplier invoices at another price have a way through | PUR-12, PUR-17 | P2P | Built (#142) |
| P-11 | Purchase to Pay gaps found in the review of #63 | PUR-2, PUR-9, PUR-12, PUR-15, PUR-19 | P2P | Built (#63, #95) |

The Plan to Manufacture audit also changed five rules that only that cycle uses: MFG-5, MFG-8, MFG-12, MFG-13 and MFG-16. They were built with the audit's fixes (#83).

## P-1. A completed production order counts what it received on its plan line

**Problem.** MFG-10 counted every production order that isn't cancelled at its planned quantity. An order for 10 that completed at 7 still took up 10 of its plan line, so the 3 that were never made couldn't be ordered again.

**Decided** (19 December). A completed order counts at what it received, and completing it short gives the rest back to its plan line. MFG-8 already counted received quantities when a plan closes, so the two now agree.

## P-2. Extra scrap can be issued, with a reason

**Problem.** MFG-15 caps issued material at the required quantity, which already includes the BOM's scrap allowance, and MFG-18 needs that material before goods are received. If more is spoiled than the allowance, the last units can't be received.

**Decided** (19 December). No over-issue for now. An order whose material runs out completes short, and with P-1 the rest goes back to its plan line to be ordered again. MFG-15 stays as it was.

Building it later means deciding whether over-issues need a limit or a role, and whether scrap is its own record or a reason on the material movement.

## P-3. A new routing can be approved while orders use the old one

**Problem.** MFG-9 required every unfinished production order to use an approved routing, so a new revision couldn't be approved while any order used the old one. In a factory with orders always in progress, it might never go live.

**Considered.** Effective dates and an approver on routings, as BOMs have. That needs three new columns and an overlap constraint.

**Decided** (19 December). The simpler option: one approved routing per item, with no dates. It can be replaced while unfinished orders use the old one, because each order has already copied its operations. The schema didn't change.

## P-4. Planning counts stock once in total, not once per plan

**Problem.** Each plan counted all the stock on hand as its own. Two approved plans that each needed 80 of a component, with 100 in stock, both bought nothing, and the second one then ran out of material.

**Decided** (19 December). A plan counts only stock that other approved plans and unfinished production orders don't still need. What a plan claims is saved with it, and the plan's screen shows it.

Open purchase orders aren't counted, which would need a contract from Purchasing. So a later plan can buy material that is already on its way.

## P-5. Posted receipts and shipments can be reversed while nothing depends on them

**Problem.** Mistakes are corrected with a reversing record, but goods receipts and production receipts have none. A goods receipt typed as 100 instead of 10 can only be corrected with a purchase return, which records goods going back to the supplier that never left.

**Agreed** (19 December) by all three cycles: a posted receipt or shipment can be reversed, with a reason, while nothing depends on it. For a goods receipt line, that means it isn't billed or returned and its goods are still in stock. For a production receipt, its goods are still in stock and its order's plan isn't closed. For a shipment, it isn't invoiced.

**Not in this release** (20 December), because it needs a reversal in each cycle and there was no time for it. What exists today:

- **Shipments** can be reversed while nothing on their order line has been invoiced (SAL-17), with or without serial numbers.
- **Goods receipts** are corrected with a purchase return (PUR-18).
- **Production receipts** can't be corrected.

## P-6. A sales order with production behind it can't be cancelled

**Problem.** SAL-2 allowed cancelling a confirmed order while nothing had shipped. Plan lines and production orders made for it would have stayed, still counted against the cancelled order line.

**Considered.** Turning the order's plan lines into lines for stock when it's cancelled. That is friendlier, but it should be its own recorded step, not a side effect of cancelling.

**Agreed** (19 December) by O2C and P2M. Cancelling is refused, and the error names the plan, while a line of the order is on:

- a plan that isn't closed, or
- a closed plan that received goods for it or still has an unfinished production order.

Production can remove the line from a draft plan, or close a plan whose line received nothing, and Sales then tries again. Once goods were received, closing isn't a way out: with 10 planned and 3 received, closing gives back 7, and the 3 stay with the order.

## P-7. Serial-numbered items are covered from start to end

**Problem.** Only production receipts created serial-numbered units, and only shipments used them. Nothing created units for purchased or counted stock, nothing put a returned unit back, and nothing stopped an item from being both purchasable and serial-numbered.

**Agreed** (19 December) by P2P, O2C and P2M: a serial-numbered item is made, not bought, and stock counts and adjustments leave it alone (CORE-11). A production receipt lists exactly one serial number per unit (MFG-19). This fits the sample company, which makes every serial-numbered product.

**Built further** (22 December). Every unit in stock has a location and moves only with its serial number named (INV-9). Units can be shipped, put back by a reversal, transferred between locations, and returned by the customer (SAL-16, SAL-17).

`SCRAPPED` is still a status that no rule uses.

## P-8. Whoever approves a document isn't the one who created it

**Problem.** PUR-3 and MFG-3 only require an approver. One Purchasing user can request goods, approve the request, order them, receive them, and record, approve and pay the invoice.

**Not in this release** (19 December, P2M and P2P). It's a known limitation. It would mean a second user per department in the sample data and reworking most existing tests, which create and approve as one user.

## P-9. Postings can't be dated into a closed period

**Problem.** CORE-7 refused only future dates. Documents could be dated into a week or month that was already reported, so reports changed after the fact.

**Decided** (19 December). An Admin sets a closed-period date that only moves forward, and nothing can be posted on or before it. It's empty until an Admin sets it. The other option was a fixed limit, such as 30 days back.

## P-10. Supplier invoices at another price have a way through

**Problem.** The three-way match needed the exact order price, and an approved order can't be edited. An invoice at any other price could never be approved or paid, even for a cent of rounding.

**Decided** by P2P (19 December). A tolerance, with no separate approval: a line passes when its net amount differs from quantity × order price by no more than the lower of 1.00 TRY and 0.5% of that amount. A larger difference is disputed, and the supplier corrects it with a corrected invoice or a credit note. We don't record the invoice again at the order price, because it must match the supplier's document.

The limit is in lira and there are no exchange rates, so on an order in another currency the amounts must be the same.

**Added** (23 December). An invoice corrected with a credit note still couldn't be approved, paid or cancelled, because the price check ignored the note. PUR-12 now counts it: the invoice passes once its credit notes take off everything it billed above the tolerance, with the VAT on it. A credit for returned goods doesn't count toward the price.

## P-11. Purchase to Pay gaps found in the review of #63

Each of these needed a rule:

- **PUR-12:** the match counts returns that a credit note settled. Before, an invoice whose returns were credited before its approval could never be approved.
- **PUR-15:** a payment is assigned to invoices in full.
- **PUR-2:** a requisition is `CLOSED` once every line is on a purchase order that isn't cancelled, and `APPROVED` again when a line comes off its last one.
- **PUR-9, PUR-19:** a supplier invoice isn't dated before its order, and a credit note isn't dated before its invoice.
- **PUR-9:** each supplier's credit note numbers are unique, as its invoice numbers are. Before, they were unique per invoice only.

The first three were built in #63 (19 December), the other two in #95 (21 December).
