#!/usr/bin/env bash
# Fresh local-only PR #6 demo. Supply PostgreSQL 18 binaries on PATH.
set -euo pipefail
cd "$(dirname "$0")/.."
root="$PWD"
mode=${1:-}
case "$mode" in ""|--smoke|--test-o2c|--browser-retry) ;; *) echo "Usage: $0 [--smoke|--test-o2c|--browser-retry]" >&2; exit 2;; esac
base=${ERP_PREVIEW_BASE_PORT:-48900}
if [[ ! "$base" =~ ^[1-9][0-9]{3,4}$ ]] || (( base + 6 > 65535 )); then
  echo "ERP_PREVIEW_BASE_PORT must be between 1000 and 65529" >&2
  exit 2
fi
ports=("$base" "$((base+1))" "$((base+2))" "$((base+3))" "$((base+4))" "$((base+5))")
scratch=$(mktemp -d /tmp/erp6ui.XXXXXX)
pids=()
cleanup() {
  for pid in ${pids[@]+"${pids[@]}"}; do kill "$pid" 2>/dev/null || true; done
  pg_ctl -D "$scratch/pg" -m fast -w stop >/dev/null 2>&1 || true
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM
unset PGDATABASE PGSERVICE PGSERVICEFILE PGUSER PGPASSWORD PGHOSTADDR PGOPTIONS
export PGHOST="$scratch/socket" PGPORT=55497 ERP_DATABASE=erp_grad_pr6_integrated_demo
if [[ -n "$mode" ]]; then export ERP_DATABASE=erp_grad_pr6_integrated_verify; fi
mkdir "$PGHOST"
initdb --auth-local=trust --auth-host=reject --no-locale -E UTF8 -D "$scratch/pg" >"$scratch/init.log"
pg_ctl -D "$scratch/pg" -l "$scratch/server.log" -o "-c listen_addresses='' -k $PGHOST -p $PGPORT -c unix_socket_permissions=0700" -w start
createdb "$ERP_DATABASE"
for sql in database/install.sql ui/h2r-demo.sql ui/o2c-demo.sql ui/o2c-finance-demo.sql ui/stock-workflow.sql ui/production-operations-demo.sql ui/goods-receipt-demo.sql ui/supplier-invoice-demo.sql ui/supplier-invoice-rehearsal.sql; do
  psql -X -q -v ON_ERROR_STOP=1 -d "$ERP_DATABASE" -f "$sql"
done
export ERP_PREVIEW_HOME="http://127.0.0.1:${ports[0]}"
export ERP_PREVIEW_H2R="http://127.0.0.1:${ports[1]}/h2r"
export ERP_PREVIEW_O2C="http://127.0.0.1:${ports[2]}/o2c"
export ERP_PREVIEW_O2C_FINANCE="http://127.0.0.1:${ports[2]}/o2c-finance"
export ERP_PREVIEW_PRODUCTION_OPS="http://127.0.0.1:${ports[4]}/production-operations"
export ERP_PREVIEW_PRODUCTION="$ERP_PREVIEW_PRODUCTION_OPS"
export ERP_PREVIEW_SUPPLIER_INVOICE="http://127.0.0.1:${ports[5]}/supplier-invoice"
export ERP_PREVIEW_STOCK="http://127.0.0.1:${ports[3]}/workflow"
export ERP_PREVIEW_GOODS_RECEIPT="http://127.0.0.1:${ports[3]}/goods-receipt"
export PYTHONDONTWRITEBYTECODE=1
apps=(server h2r_server o2c_server workflow_server production_server supplier_invoice_server)
for i in 0 1 2 3 4 5; do
  python3 "ui/${apps[$i]}.py" --port "${ports[$i]}" >"$scratch/${apps[$i]}.log" 2>&1 &
  pids+=("$!")
done
if [[ "$mode" == "--test-o2c" ]]; then
  curl --silent --show-error --fail --retry 3 --retry-connrefused --max-time 5 "$ERP_PREVIEW_O2C" >/dev/null
  python3 ui/o2c-http-test.py
  exit 0
fi
for route in \
 "http://127.0.0.1:${ports[0]}/api/overview" "http://127.0.0.1:${ports[0]}/api/people" \
 "http://127.0.0.1:${ports[0]}/api/history" "http://127.0.0.1:${ports[0]}/api/stock" \
 "http://127.0.0.1:${ports[0]}/api/production" \
 "http://127.0.0.1:${ports[0]}/api/receipt-audit" "http://127.0.0.1:${ports[1]}/api/h2r" \
 "http://127.0.0.1:${ports[2]}/api/o2c" "http://127.0.0.1:${ports[3]}/api/workflow" "http://127.0.0.1:${ports[3]}/api/goods-receipt" \
 "http://127.0.0.1:${ports[2]}/api/o2c-finance" "http://127.0.0.1:${ports[4]}/api/production-operations" \
 "http://127.0.0.1:${ports[5]}/api/supplier-invoice"; do
  curl --silent --show-error --fail --retry 3 --retry-connrefused --max-time 5 "$route" >/dev/null
done
for i in 0 1 2 3 4 5; do
  if ! kill -0 "${pids[$i]}" 2>/dev/null; then
    echo "${apps[$i]} did not start on port ${ports[$i]}" >&2
    cat "$scratch/${apps[$i]}.log" >&2
    exit 1
  fi
done
echo "All 13 dashboard and workflow endpoints responded successfully."
if [[ "$mode" == "--browser-retry" ]]; then
  python3 ui/p2p-browser-retry-test.py "$((base+6))"
  exit 0
fi
if [[ "$mode" == "--smoke" ]]; then
  dashboard=$(curl --silent --show-error --fail "$ERP_PREVIEW_HOME")
  [[ "$dashboard" == *"$ERP_PREVIEW_PRODUCTION_OPS"* && "$dashboard" == *"$ERP_PREVIEW_O2C_FINANCE"* ]]
  curl --silent --show-error --fail "$ERP_PREVIEW_PRODUCTION_OPS" >/dev/null
  curl --silent --show-error --fail "$ERP_PREVIEW_O2C_FINANCE" >/dev/null
  python3 ui/h2r-http-test.py
  python3 ui/o2c-http-test.py
  python3 ui/o2c-finance-http-test.py
  python3 ui/production-operations-http-test.py
  python3 ui/goods-receipt-http-test.py
  python3 ui/supplier-invoice-http-test.py
  python3 ui/receipt-to-invoice-http-test.py
  python3 ui/supplier-approval-payment-http-test.py
  python3 ui/supplier-invoice-rehearsal-test.py
  psql -X -qAt -v ON_ERROR_STOP=1 -d "$ERP_DATABASE" -f "$root/database/tests/consistency-checks.sql"
  exit 0
fi
printf 'Overview: %s\nH2R: %s\nO2C: %s\nSales finance: %s\nStock: %s\nGoods receipt: %s\nProduction: %s\nSupplier invoice: %s\n' \
 "$ERP_PREVIEW_HOME" "$ERP_PREVIEW_H2R" "$ERP_PREVIEW_O2C" "$ERP_PREVIEW_O2C_FINANCE" "$ERP_PREVIEW_STOCK" "$ERP_PREVIEW_GOODS_RECEIPT" "$ERP_PREVIEW_PRODUCTION" "$ERP_PREVIEW_SUPPLIER_INVOICE"
wait
