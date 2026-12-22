# English Sales order rehearsal

Standalone development preview for ERP-Grad. It speaks to the real Sales API and reads posted shipment quantities, available-to-ship quantities, and today’s invoiceable quantities from PostgreSQL-backed order detail. It can record an invoice and a payment already received; it never initiates a money transfer.

Use **synthetic data only**. This is neither a production service nor the common four-cycle application. Do not put it behind a reverse proxy or expose it on a network. No credentials are included.

## Run locally

1. Start a disposable PostgreSQL instance and the .NET ERP API from the same reviewed source with Development settings and synthetic users. Bind the API to `127.0.0.1` (default preview target port: `5085`). See the repository README for the migrator and development-user setup.
2. With Node.js 24 or newer, run `node server.mjs` from this directory. Open `http://127.0.0.1:5095/` in Chrome and use the synthetic Sales account. If those ports are occupied, `ERP_API_PORT` and `ERP_UI_PORT` select numeric ports only, never another host. Stop the preview with Ctrl-C.
3. To test the preview, run `node --test` from this directory. The proxy regression tests start disposable loopback listeners.

The preview binds to loopback and forwards only explicitly supported API paths to a fixed loopback host. The server still authenticates requests and authorizes Sales mutations. Leave the preview on the same local API binding during a rehearsal. If that binding changes or a save outcome is unclear, read the order and receipt history before making another write. The normal shipment action does not support serialized items or backdated shipment posting. Invoice-ready quantities are an as-of-today read; the write command still revalidates the requested date and quantity.

The weekly Sales report remains separate. The API additions do not change order or inventory write rules, nor do they add credit-note, refund, or return workflows.

## Numbered shipment rehearsal (local #69 API required)

This preview routes its shipment controls only to the shipment-document API, not to
the legacy direct-post route. Prepare on a confirmed order line, choose the stock
location and an active employee, then read the returned document number and print
its number-only label. The active-employee directory is not an eligible-only
directory: the server verifies active Sales/Admin account eligibility on save.
Search by name or employee number to narrow the first 12 results. The preview does
not request Admin account lists or expose directory contact details.

Retrieve a document by its numeric ID on the same order. The last verified ID
can be reopened with GET after a reload on the same signed-in account and verified
connection. A different responsible person signs in and enters that document ID.
Only that person sees the completion action; #69 enforces the rule independently.
Prepared quantity is not a stock reservation. Completion uses actual quantity,
posts stock in the backend, and returns the same document plus its posted shipment.
A creator or Admin can change responsibility before completion, without moving stock.

This is a standalone, loopback-only development preview. There is no document
collection/search endpoint and no claim of an eligible-only picker or shared React
screen. Direct shipment creation via the legacy endpoint returns `409 sales_shipment_document_required`; the separate reversal endpoint remains available.
