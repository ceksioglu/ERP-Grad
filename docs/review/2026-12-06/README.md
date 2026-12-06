# ERP review snapshot — 6 December 2026

Based on PR #7 at `0bca4da`. This snapshot changes no runtime code or existing pull request.

- The legacy integration SQL and H2R test patch are preserved for review only. They are not part of the shared-core test suite; the SQL requires the older schema and a disposable database.
- The H2R presentation notes record earlier verification; they are not faculty approval.
- Open O2C demo UI findings: keep the pending shipment identifier across reloads; report a stock refresh failure separately from the confirmed shipment result. These findings are not fixes or evidence of double posting.
- PR #6 removes the legacy P2P schema that PR #9 edits. PR #7 targets PR #6; do not reintroduce the legacy schema wholesale.
