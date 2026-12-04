# PR #6 stock workflow
This local-only demo illustrates a purchase receipt and a sale shipment for the
same item: receive 8 units, ship 5 units, and see 3 units remain. This is not a
production endpoint. Its shipment fixture is deliberately separate from the
general O2C shipment service. It calls the shared backend P2P transaction for
the purchase receipt; it does not install a new permanent business-rule function.

On an **isolated** PostgreSQL 18 instance with the PR #6 seed data:
```sh
createdb erp_grad_pr6_stock_demo
psql -X -v ON_ERROR_STOP=1 -d erp_grad_pr6_stock_demo -f database/install.sql
psql -X -v ON_ERROR_STOP=1 -d erp_grad_pr6_stock_demo -f ui/stock-workflow.sql
ERP_DATABASE=erp_grad_pr6_stock_demo python3 ui/workflow_server.py
```
Open http://127.0.0.1:48775/workflow. The optional `--receipt-sql` argument
locates the backend SQL if it is not under `backend/p2p/post_receipt.sql`.
Retrying either of the two demo buttons must not change stock twice.
