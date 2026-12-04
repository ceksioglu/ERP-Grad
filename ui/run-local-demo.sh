#!/usr/bin/env bash
# Fresh local-only PR #6 demo. Supply PostgreSQL 18 binaries on PATH.
set -euo pipefail
cd "$(dirname "$0")/.."
root="$PWD"
mode=${1:-}
case "$mode" in ""|--smoke|--test-o2c) ;; *) echo "Usage: $0 [--smoke|--test-o2c]" >&2; exit 2;; esac
scratch=$(mktemp -d /tmp/erp6ui.XXXXXX)
ports=(48900 48901 48902 48903)
pids=()
cleanup() {
  for pid in "${pids[@]}"; do kill "$pid" 2>/dev/null || true; done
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
for sql in database/install.sql ui/h2r-demo.sql ui/o2c-demo.sql ui/stock-workflow.sql; do
  psql -X -q -v ON_ERROR_STOP=1 -d "$ERP_DATABASE" -f "$sql"
done
export ERP_PREVIEW_HOME="http://127.0.0.1:${ports[0]}"
export ERP_PREVIEW_H2R="http://127.0.0.1:${ports[1]}/h2r"
export ERP_PREVIEW_O2C="http://127.0.0.1:${ports[2]}/o2c"
export ERP_PREVIEW_STOCK="http://127.0.0.1:${ports[3]}/workflow"
export PYTHONDONTWRITEBYTECODE=1
apps=(server h2r_server o2c_server workflow_server)
for i in 0 1 2 3; do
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
 "http://127.0.0.1:${ports[2]}/api/o2c" "http://127.0.0.1:${ports[3]}/api/workflow"; do
  curl --silent --show-error --fail --retry 3 --retry-connrefused --max-time 5 "$route" >/dev/null
done
echo "All nine dashboard and workflow endpoints responded successfully."
if [[ "$mode" == "--smoke" ]]; then
  python3 ui/o2c-http-test.py
  psql -X -qAt -v ON_ERROR_STOP=1 -d "$ERP_DATABASE" -f "$root/database/tests/consistency-checks.sql"
  exit 0
fi
printf 'Overview: %s\nH2R: %s\nO2C: %s\nStock: %s\n' "$ERP_PREVIEW_HOME" "$ERP_PREVIEW_H2R" "$ERP_PREVIEW_O2C" "$ERP_PREVIEW_STOCK"
wait
