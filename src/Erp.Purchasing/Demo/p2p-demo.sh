#!/usr/bin/env bash
# Purchase to Pay, end to end, through the running API:
#   requisition -> approved order -> goods receipt (8 accepted, 2 rejected) -> stock +8
#   -> supplier invoice -> three-way match -> approval -> payment.
#
#   src/Erp.Purchasing/Demo/p2p-demo.sh <password>       the password you gave scripts/dev-secrets.sh
#
# Needs the API running (dotnet run --project src/Erp.Api) on a database built with --seed, plus curl.
# Runs in Git Bash on Windows too. ERP_API changes the address (default http://localhost:5080).
set -euo pipefail

password="${1:?Usage: p2p-demo.sh <password of the development users>}"
api="${ERP_API:-http://localhost:5080}"
item=2          # HM-0002, MDF board, counted in pieces
supplier=2      # T-0002, sells HM-0002 at 1200 TRY
department=3    # STN, purchasing
location=1      # DEPO-ANA, main warehouse
today="$(date +%F)"

json() { sed -n "s/.*\"$1\":\"\{0,1\}\([^,\"}]*\).*/\1/p" | head -n 1; } # a field of a one-line JSON body
uuid() { printf '%04x%04x-%04x-4%03x-a%03x-%04x%04x%04x' $RANDOM $RANDOM $RANDOM $((RANDOM % 4096)) $((RANDOM % 4096)) $RANDOM $RANDOM $RANDOM; }
call() { # method path [body]
    local response status
    response="$(curl -sS -w '\n%{http_code}' -X "$1" "$api$2" -H "Authorization: Bearer $token" -H 'Content-Type: application/json' \
        -H 'Accept-Language: en-US' -H "Idempotency-Key: $(uuid)" ${3:+-d "$3"})"
    status="$(tail -n 1 <<< "$response")"
    body="$(sed '$d' <<< "$response")"
    if [ "${status:0:1}" != 2 ]; then
        echo "  $1 $2 failed with $status: $body" >&2
        exit 1
    fi
}
stock() { call GET "/api/stock/balances?itemId=$item&locationId=$location"; json quantity <<< "$body"; }

echo "Signing in as purchasing"
token="$(curl -sS -X POST "$api/api/auth/login" -H 'Content-Type: application/json' \
    -d "{\"userName\":\"purchasing\",\"password\":\"$password\"}" | json accessToken)"
[ -n "$token" ] || { echo "Sign-in failed: check the password and that the API is running at $api." >&2; exit 1; }

before="$(stock)"
echo "Stock of HM-0002 at DEPO-ANA before: ${before:-0}"

echo "1. Purchase requisition for 10 boards"
call POST /api/purchase-requisitions "{\"departmentId\":$department,\"requiredBy\":\"$today\",\"priority\":\"HIGH\",\"lines\":[{\"itemId\":$item,\"quantity\":10}]}"
requisition="$(json requisitionId <<< "$body")"
echo "   $(json requisitionNo <<< "$body") created"
call POST "/api/purchase-requisitions/$requisition/submit"
call POST "/api/purchase-requisitions/$requisition/approve"
echo "   submitted and approved"

echo "2. Purchase order from the requisition"
call POST "/api/purchase-requisitions/$requisition/purchase-orders" "{\"supplierId\":$supplier}"
order="$(json orderId <<< "$body")"
orderLine="$(json orderLineId <<< "$body")"
echo "   $(json orderNo <<< "$body") at $(json unitPrice <<< "$body") TRY per board"
call POST "/api/purchase-orders/$order/approve"
call POST "/api/purchase-orders/$order/send"
echo "   approved and sent to the supplier"

echo "3. Goods receipt: 8 accepted, 2 rejected"
call POST "/api/purchase-orders/$order/receipts" \
    "{\"locationId\":$location,\"deliveryNoteNo\":\"IRS-DEMO-$RANDOM\",\"lines\":[{\"orderLineId\":$orderLine,\"acceptedQuantity\":8,\"rejectedQuantity\":2,\"rejectionReason\":\"Broken edge\"}]}"
receipt="$(json receiptId <<< "$body")"
receiptLine="$(json receiptLineId <<< "$body")"
echo "   $(json receiptNo <<< "$body") posted, stock movement $(json movementId <<< "$body")"
after="$(stock)"
echo "   Stock of HM-0002 at DEPO-ANA after: $after (only the 8 accepted boards entered stock)"

echo "4. Supplier invoice for the 8 accepted boards, 20% VAT"
call POST /api/supplier-invoices "{\"orderId\":$order,\"invoiceNo\":\"FAT-DEMO-$RANDOM\",\"issuedOn\":\"$today\",\"lines\":[{\"receiptLineId\":$receiptLine,\"quantity\":8,\"taxRate\":20}]}"
invoice="$(json invoiceId <<< "$body")"
total="$(json totalAmount <<< "$body")"
echo "   $(json invoiceNo <<< "$body"): total $total TRY"

echo "5. Three-way match (order, receipt, invoice)"
call GET "/api/supplier-invoices/$invoice/three-way-match"
echo "   matched: $(json matched <<< "$body")"
call POST "/api/supplier-invoices/$invoice/approve"
echo "   invoice approved"

echo "6. Payment"
call POST /api/supplier-payments "{\"supplierId\":$supplier,\"paidOn\":\"$today\",\"paymentMethod\":\"EFT\",\"currencyCode\":\"TRY\",\"amount\":$total,\"allocations\":[{\"invoiceId\":$invoice,\"amount\":$total}]}"
echo "   $(json paymentNo <<< "$body") paid $total TRY"
call GET "/api/supplier-invoices/$invoice"
echo "   balance due now: $(json balanceDue <<< "$body") TRY"
echo "Done. Receipt $receipt, order $order, invoice $invoice."
