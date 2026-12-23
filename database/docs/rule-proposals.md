# Proposed Rule Changes

These changes come from the 19 December 2026 audits of Purchase to Pay and Plan to Manufacture. They are not rules yet. [backend-rules.md](backend-rules.md) stays the reference until the team agrees on each one. Once a proposal is agreed, its text moves into the table it belongs to, with a rule number, and its owner builds it.

Each proposal says what goes wrong today, the rule we propose, what the team has to decide, and where it stands.

## Summary

| # | Proposal | Rules | Owner | Status |
| --- | --- | --- | --- | --- |
| P-1 | A completed production order counts what it received on its plan line | MFG-10 | P2M | Decided |
| P-2 | Extra scrap can be issued, with a reason | MFG-15, MFG-18 | P2M | Decided |
| P-3 | Routings get effective dates, like BOMs | MFG-3, MFG-9 | P2M | Decided |
| P-4 | Planning counts stock once in total, not once per plan | Calculations, MFG-23 | P2M | Decided |
| P-5 | Posted receipts and shipments can be reversed while nothing depends on them | Rule 4, PUR-4, MFG-20, SAL-14 | Each cycle, Inventory | Agreed: after the deadline |
| P-6 | Cancelling a sales order decides what happens to its production | SAL-2, MFG-7, MFG-8 | O2C, P2M | Agreed |
| P-7 | Serial-numbered items are covered from start to end | MFG-1, MFG-19, SAL-16 | Core, P2P, O2C, P2M | Agreed: narrow |
| P-8 | Whoever approves a document isn't the one who created it | PUR-3, MFG-3 | P2P, P2M | Not now |
| P-9 | Postings can't be dated into a closed period | CORE-7 | Foundation | Decided |
| P-10 | Supplier invoices at another price have a way through | PUR-12, PUR-17 | P2P | Decided |
| P-11 | Purchase to Pay gaps found in the review of PR #63 | PUR-9, PUR-12, PUR-15, PUR-19 | P2P | 3 built in #63, 2 in #95 |

## Already changed in the P2M fix PR

The P2M audit also changed five rules that only Plan to Manufacture uses. They are in the P2M fix PR, next to the code, not here:

- MFG-5: a sub-assembly that approval would have to start making before the plan period is bought instead, if it can be.
- MFG-8: closing a plan gives back to each order line what its plan lines planned but their production orders didn't receive.
- MFG-12: a production order's dates are inside the plan's period, and it uses the BOM its plan line was planned with.
- MFG-13: completing an order needs a finish date that isn't before its last receipt.
- MFG-16: a completed order takes no receipt dated after it finished, and none once its plan is closed.

## P-1. A completed production order counts what it received on its plan line

**Today.** MFG-10 counts every production order that isn't cancelled at its planned quantity. An order for 10 that completes at 7 still takes up 10 of its plan line, so the 3 that were never made can't be ordered again from that line.

**Proposed rule.** MFG-10: "Production orders that aren't cancelled can't exceed the plan line quantity, counting a completed order at what it received, and the line can't be cut below them." Completing an order short gives the rest back to the plan line's assigned quantity.

**To decide.** Nothing beyond agreeing. MFG-8 already counts received quantities when a plan closes, so this makes the two agree.

**Decided** (P2M, 19 December). Agreed as proposed. The P2M pull request that builds it moves the rule into backend-rules.md.

## P-2. Extra scrap can be issued, with a reason

**Today.** MFG-15 caps issued material at the required quantity, which already includes the BOM's scrap allowance, and MFG-18 needs that material before goods are received. If more material is spoiled than the allowance, the last units can never be received. The order can only complete short (see P-1).

**Proposed rule.** MFG-15: "Issued material can't exceed the required quantity, except an over-issue with a reason, which is recorded as scrap on the order." The required quantity itself still can't be raised by hand.

**To decide.**

- Whether over-issues need a limit, such as a percentage of the required quantity, or a role.
- Whether scrap is its own record or a reason on the material movement.

**Decided** (P2M, 19 December). No over-issue for now. An order whose material runs out completes short, and with P-1 the rest goes back to its plan line to be ordered again. MFG-15 stays as it is.

## P-3. Routings get effective dates, like BOMs

**Today.** An item has one approved routing, with no dates. MFG-9 says an unfinished production order must still use an approved routing, so approving a new revision fails while any order uses the old one. In a factory with orders always in progress, a new routing may never go live. Routings also record no approver, while BOMs, requisitions and orders do.

**Proposed rule.** Routings follow MFG-3: "An approved routing has an approver, and approved routings for one item can't overlap in time." A production order uses the routing in effect on its planned start (MFG-9), and approving a new revision ends the earlier one the day before it starts, as BOM approval does.

**To decide.**

- This needs `effective_from`, `effective_to` and `approved_by` on `engineering.routing`, and an overlap constraint.
- The simpler option is to keep one approved routing per item, and let an unfinished order keep using an obsolete one it already copied. Its operations are copied onto the order anyway.

**Decided** (P2M, 19 December). The simpler option: one approved routing per item, with no dates. A new revision can be approved while unfinished orders use the old one, because each order has already copied its operations. MFG-9 changes to say so. No schema change.

## P-4. Planning counts stock once in total, not once per plan

**Today.** "Stock used for planning" (Calculations) is the total on hand across all locations, saved once per plan. Each plan counts all of it as its own. Two approved plans that each need 80 of a component, with 100 in stock, both buy nothing; material issues for the second one then fail with `insufficient_stock`. Material already on order isn't counted either, so a later plan buys it again.

**Proposed rule.** "Stock used for planning: the total on hand across all locations, less what other approved plans and unfinished production orders still need of it and haven't been issued, plus what open purchase orders will still deliver."

**To decide.**

- **Keep as is:** a documented limitation of a project-sized MRP.
- **Net against unclaimed stock only:** subtract other approved plans and unfinished orders.
- **Also count incoming purchase orders and requisitions:** needs a read contract from Purchasing.

**Decided** (P2M, 19 December). Net against unclaimed stock: "Stock used for planning: the total on hand across all locations, less what other approved plans and unfinished production orders still need of it and haven't been issued." Open purchase orders aren't counted, so no contract from Purchasing is needed.

## P-5. Posted receipts and shipments can be reversed while nothing depends on them

**Today.** Backend rule 4 says to correct mistakes with a reversing record. Goods receipts (PUR-4), production receipts (MFG-20) and shipments (SAL-14) are final, but none has a reversal, except shipments before they are invoiced (SAL-17). A goods receipt typed as 100 instead of 10 can only be "fixed" with a purchase return, which records goods going back to the supplier that never left.

**Proposed rule.** "A posted goods receipt, production receipt or shipment can be reversed while nothing depends on it. The reversal posts the reversing movement (INV-8) and lowers the running totals the document raised." Nothing depends on it when:

- **Goods receipt line:** not billed and not returned.
- **Production receipt:** its goods are still in stock, and its order's plan isn't closed.
- **Shipment:** not invoiced.

**To decide.** Whether a reversal needs a reason, and which role may post it.

**Proposed by P2M, for O2C and P2P to agree** (19 December). A reversal needs a reason, and the cycle's own writers (and Admin) may post it, as the Sales shipment reversal already does.

**Agreed** by P2P and O2C (19 December), with these details:

- **Goods receipt line (P2P):** nothing depends on it when it isn't billed, it isn't returned, and its accepted quantity is still in stock, so the reversing movement can't take stock negative. The reversal lowers the order line's received quantity, and a RECEIVED order goes back to SENT.
- **Shipment (O2C):** authorized Sales users or Admin post it. The invoice and return checks stay, with no Admin override. The original shipment stays as it is, with one linked reversing stock movement. Partial and serial-numbered reversals aren't part of the first delivery.

**After the deadline** (20 December). Nobody builds P-5 before 27 December. It needs reversal support in Inventory and a reversal in each cycle, and that doesn't fit the last week. Until then, the corrections that exist today stay: a purchase return for a goods receipt, and reversing a shipment's movement before it's invoiced (SAL-17). A production receipt has no correction until then.

## P-6. Cancelling a sales order decides what happens to its production

**Today.** SAL-2 allows cancelling a confirmed order while nothing has shipped. Plan lines (MFG-7, MFG-8) and production orders made for it would stay, still counted against the cancelled order line. Sales hasn't built cancelling yet, so this is the moment to decide.

**Proposed rule**, one of:

- **Refuse:** "A sales order can't be cancelled while a plan line is made for one of its lines. Remove the plan line from the draft, or close its plan first."
- **Keep the work for stock:** "Cancelling a sales order turns its plan lines into lines for stock and gives back their planned quantity."

**To decide.** Which of the two. Keeping the work is friendlier, but it needs a contract from Sales to P2M.

**Agreed by O2C and P2M** (19 December). Refuse: "A sales order can't be cancelled while one of its lines is on a plan line that still depends on it: one on a plan that isn't closed, or one on a closed plan that received goods or still has an unfinished production order. The error names the plan." Production can remove the line from a draft plan, or close a plan whose line received nothing, and Sales tries again. Closing isn't a way out once goods were received: with 10 planned and 3 received, closing gives back 7, and the 3 stay with the order. Keeping the work for stock can come later, as a separate flow that is recorded, not as part of cancelling.

## P-7. Serial-numbered items are covered from start to end

**Today.** Only production receipts create serial-numbered units (MFG-19), and only shipments use them (SAL-16).

- **Not covered:** nothing creates units for a purchased serial-numbered item or for opening stock, nothing puts a returned unit back in stock, and `SCRAPPED` is a status with no rule.
- **No guard:** nothing stops an item from being both purchasable and serial-numbered.
- **Rule wording:** MFG-19 says "there can't be more serial numbers than units received", while the backend requires exactly one per unit.

**Proposed rule**, one of:

- **Narrow:** "A serial-numbered item is made, not bought: it can't be purchasable. Stock counts and adjustments can't change it." Plus MFG-19: "A receipt lists exactly one serial number per unit received."
- **Full lifecycle:** goods receipts and stock counts list serial numbers too, a sales return puts its units back in stock, and scrapping marks a unit `SCRAPPED`.

**To decide.** Narrow or full. Narrow fits the sample company, which makes every serial-numbered product.

**Proposed by Core and P2M, for P2P and O2C to agree** (19 December). Narrow: a serial-numbered item is made, not bought, and stock counts and adjustments can't change it. MFG-19 says exactly one serial number per unit received.

**Agreed, narrow,** by P2P and O2C (19 December). The guard sits on the item in Core: a serial-numbered item can't be purchasable. PUR-1 already refuses items that aren't purchasable, and the two serial-numbered items in the sample data already aren't, so nothing changes for P2P's data or tests. Sales ships only an existing, eligible serial number from the dispatch location, and serial-numbered shipments stay disabled until the serial state, the shipment and the stock movement can be checked together.

## P-8. Whoever approves a document isn't the one who created it

**Today.** PUR-3 and MFG-3 only require an approver. One Purchasing user can request goods, approve the request, create and approve the order, receive the goods, record and approve the invoice, and pay it.

**Proposed rule.** "Whoever approves a purchase requisition, purchase order or supplier invoice isn't the employee who requested, created or recorded it." The same could apply to BOMs and production plans.

**To decide.**

- Which documents it covers.
- Whether an Admin may approve their own, for the demo.
- The development users need a second Purchasing user (and a second Production user, if it covers BOMs and plans).

**Proposed by P2M** (19 December). Not before the deadline. Approval stays approver-only, and the docs name it as a known limitation. Turning it on would mean reworking most existing tests, which create and approve as one user. P2P agreed (19 December).

## P-9. Postings can't be dated into a closed period

**Today.** CORE-7 refuses only future dates. Invoices, payments and receipts can be dated into a week or month that was already reported, so weekly reports change after the fact.

**Proposed rule.** CORE-7: "Posting dates can't be in the future, nor on or before the closed-period date." An Admin sets the closed-period date, and it only moves forward.

**To decide.** A closed-period date, or a fixed limit such as 30 days back. It would live in `IPostingRules`, which is foundation code.

**Decided** (foundation, 19 December). A closed-period date: an Admin sets it, it only moves forward, and `IPostingRules` refuses postings on or before it. It's empty until an Admin sets it, so existing data and tests don't change.

## P-10. Supplier invoices at another price have a way through

**Today.** The three-way match (PUR-12) needs the exact order price, and an approved order can't be edited (PUR-17). An invoice at any other price can never be approved, so it can never be paid, even when the difference is a cent of rounding or a price the buyer agreed to.

**Proposed rule**, one or both of:

- **Tolerance:** "A price difference within the tolerance passes the match", for example 0.5% or 1 lira a line.
- **Approval:** "A larger difference can be approved by someone other than the invoice's recorder, with a reason."

**To decide.** The tolerance, and whether price-difference approval is needed at all.

**Decided by P2P** (19 December). Tolerance only, no separate approval. PUR-12: "An invoice line passes the price check when its net amount differs from quantity × order price by no more than the lower of 1.00 TRY and 0.5% of that amount." A larger difference doesn't pass: the invoice is disputed, and the supplier corrects it with a corrected invoice or a credit note. We don't record it again at the order price, because the recorded invoice must match the supplier's document.

**Built** (P2P, 22 December), with PUR-12 in [backend-rules.md](backend-rules.md) updated. The limit is in lira and there are no exchange rates, so on an order in another currency the amounts must be the same.

**Credit notes** (23 December). The audit of 23 December found that an invoice corrected with a credit note could not be approved, paid or cancelled, because the price check ignored the note. PUR-12 now counts it: an invoice above the tolerance passes once its credit notes take off everything it billed too much, with the VAT on it: the tolerance itself is still on the net amount. A credit for returned goods doesn't count toward the price.

## P-11. Purchase to Pay gaps found in the review of PR #63

These were posted to PR #63. Each needs a rule so the fix has something to follow:

- **PUR-12:** the match counts returns that a credit note settled. "Billed" means billed less credited returns, on the receipt line as on the order line. Without this, an invoice whose returns were credited before it was approved can never be approved.
- **PUR-15:** "A payment's allocations add up to its amount." Or, if a payment can be partly allocated, a later allocation command and a rule for it.
- **Requisition status, new under PUR-2:** "A requisition is CLOSED once every line is on a purchase order that isn't cancelled, and goes back to APPROVED when a line comes off its last one."
- **PUR-9 and PUR-19:** "A supplier invoice isn't dated before its order, and a supplier credit note isn't dated before its invoice." Sales has the same in SAL-9.
- **PUR-9:** "Each supplier's credit note numbers are unique", as its invoice numbers are. Today they are unique per invoice only.

**Built in #63** (188a50b, 19 December): the first three, with a regression test each. The match counts credited returns on the receipt line too, a payment is assigned to invoices in full (`payment_not_allocated`), and a requisition goes back to APPROVED when a line comes off its last live order. The two dating rules and the credit note numbers are in P2P's follow-up, #95.
