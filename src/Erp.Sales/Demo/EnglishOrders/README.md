# Legacy Sales: recovery only

The shared ERP app is the only place for new Sales work. This standalone loopback
preview is retained temporarily so the original browser tab can reconcile an
already-submitted operation. It can read existing orders, invoices and receipts;
it cannot start a new operation from its UI. This is a compatibility UI, not a new
server-side security boundary. It is for synthetic development data only.

## Drain before retirement

1. Keep the existing browser tab, exact origin and existing local proxy/API
   connection open while finishing an outstanding action. Do not restart either
   server, clear browser state, move data to another origin, or use a different
   account to retry. Do not log or export browser storage, raw payment data or keys.
2. Sign in as the original account and use **Retry the same request** only when
   the original binding still verifies. The prior body and key are fixed. Wait
   for the confirmed result and read its receipt. The original account's record
   is not cleared until the existing response-verification rules permit it.
3. If Retry is unavailable, do not send a fresh write. In the shared app, first
   check the authorized history and receipt for the exact order, invoice,
   reference, amount and date. A confirmed matching receipt needs no new write.
   If a match is missing, conflicting or cannot be verified, stop and ask the
   demo operator to reconcile the authorized audit ledger. Absence in one view
   alone is not proof an attempt never committed.
4. Only remove this preview after every original legacy tab with outstanding
   work has been reconciled. A different origin has no access to the prior
   tab's state, and a replacement upstream connection cannot recover its lease.
   The shared app does not migrate, copy or replay legacy browser data.

If operating the existing preview, keep its established loopback origin (the
historical default was `http://127.0.0.1:5095/`). Starting a replacement server
never recreates an old write lease, even on the same port. Do not expose the
preview on a network. Existing proxy rules and API/role checks remain unchanged.
`node --test` runs its standalone regression tests on disposable loopback ports.
