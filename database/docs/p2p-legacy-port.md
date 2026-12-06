# P2P integrity: legacy PR #9 on the shared schema

Do not merge the old `database/sql/p2p_schema.sql` over PR #6.
Use `database/install.sql`, the shared `purchasing` schema, and the
current `data-dictionary.md`. The archived schema is not installed.

| Legacy change | Shared-schema equivalent |
| --- | --- |
| Seed several lines without scalar `RETURNING INTO` | `seed/sample-data.sql` uses set-based inserts. The two-line requisition, PO, receipt and invoice chain now has a read-only regression. |
| Match the receipt or invoice supplier to the order | A receipt gets its supplier through its PO; invoice supplier and currency are checked against that PO. |
| Prevent mixing document lines from different orders or items | Named composite foreign keys tie the requisition, PO, receipt and invoice together. Purchasing tests check both sides of the invoice-line link, with the same supplier, currency and item on the two orders. |
| Use valid source lines for three-way matching | The demo audit view derives the match from the stored invoice line, receipt line and PO line. No legacy editable match table is restored. |
| Keep invoice totals aligned with line amounts | The demo invoice writer derives rounded line amounts and tax before writing the header. The database suite checks persisted totals; this is not a legacy deferred subtotal trigger. |
| Cross-module integration | The current `full-cycle-test.sql` covers purchase receipt → production → shipment. The UI smoke suite also covers receipt → invoice → approval → demo payment. |

This is verification for the PostgreSQL demo, not the future .NET endpoints.
The demo requires a receipt before recording an invoice line. The early-invoice
header workflow in PUR-11 still needs separate backend implementation and tests.
