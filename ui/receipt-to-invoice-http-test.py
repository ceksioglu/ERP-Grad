"""Validate the Goods Receipt → Supplier Invoice lifecycle on the same isolated DB."""
from datetime import date, timedelta
from decimal import Decimal
import json
import os
import subprocess
from urllib.error import HTTPError
from urllib.parse import urlsplit
from urllib.request import ProxyHandler, Request, build_opener
from uuid import uuid4

DB = "erp_grad_pr6_integrated_verify"
assert os.environ.get("ERP_DATABASE") == DB and "/erp6ui." in os.environ.get("PGHOST", "")
G = os.environ["ERP_PREVIEW_GOODS_RECEIPT"]
I = os.environ["ERP_PREVIEW_SUPPLIER_INVOICE"]
assert urlsplit(G).hostname == urlsplit(I).hostname == "127.0.0.1"
OPENER = build_opener(ProxyHandler({}))


def call(page, dto=None, expected=200):
    dest = urlsplit(page)
    api = f"{dest.scheme}://{dest.netloc}/api{dest.path}"
    headers = {"Origin": f"http://{dest.netloc}", "Content-Type": "application/json", "X-ERP-Demo": "1"}
    try:
        res = OPENER.open(Request(api, data=None if dto is None else json.dumps(dto).encode(), headers=headers), timeout=8)
    except HTTPError as error:
        res = error
    with res:
        result = json.load(res)
        assert res.status == expected, (res.status, expected, result)
        return result


def db(query):
    o = subprocess.check_output(["psql", "-X", "-w", "-qAt", "-v", "ON_ERROR_STOP=1", "-d", DB, "-c", query], timeout=4)
    return json.loads(o)


assert db("SELECT to_json(inet_server_addr() IS NULL)") is True
with OPENER.open(G, timeout=5) as response:
    assert f'data-url="{I}"' in response.read().decode()
m = call(G)
order = next(o for o in m["orders"] if o["order_no"] == "PO-INV-UI-101")
line = order["lines"][0]
loc = next(r["location_id"] for r in m["locations"] if r["code"] == "WH-BURSA")
item = line["item_id"]
assert type(loc) is int and type(item) is int


def snapshot():
    return db(f"""SELECT json_build_object(
     'stock',COALESCE((SELECT quantity_on_hand::text FROM inventory.stock_balance WHERE item_id={item} AND location_id={loc}),'0'),
     'moves',(SELECT count(*) FROM inventory.stock_movement WHERE item_id={item} AND location_id={loc}),
     'receipts',(SELECT count(*) FROM purchasing.goods_receipt WHERE receipt_no='GR-PUR-E2E-01'),
     'invoices',(SELECT count(*) FROM purchasing.supplier_invoice WHERE invoice_no='PUR-E2E-01'),
     'financial_state',(SELECT json_agg(json_build_array(status,paid_amount,approved_by)) FROM purchasing.supplier_invoice WHERE invoice_no='PUR-E2E-01')
    )""")


before = snapshot()
assert before["receipts"] == before["invoices"] == 0
assert not any(r["receipt_no"] == "GR-PUR-E2E-01" for r in call(I)["receipts"])
receipt = {"order_id": order["order_id"], "order_line_id": line["order_line_id"], "location_id": loc,
           "accepted_quantity": "1", "receipt_no": "GR-PUR-E2E-01", "delivery_note_no": "DN-PUR-E2E-01"}
posted = call(G, receipt)
assert posted["result"] == "received"
assert call(G, receipt) == {"result": "already_received", "receipt_id": posted["receipt_id"]}
received = snapshot()
assert Decimal(received["stock"]) == Decimal(before["stock"]) + 1
assert received["moves"] == before["moves"] + 1 and received["receipts"] == 1
found = next(r for r in call(I)["receipts"] if r["receipt_no"] == receipt["receipt_no"])
assert found["order_no"] == order["order_no"] and found["available"] == "1.000"

issued = date.fromisoformat(m["today"])
invoice = dict(receipt_line_id=found["receipt_line_id"], invoice_no="PUR-E2E-01",
               issued_on=issued.isoformat(), due_on=(issued+timedelta(days=30)).isoformat(),
               quantity="1", unit_price="105", tax_rate="20")
i = call(I, invoice, 201)["invoice"]
assert (i["receipt_no"],i["subtotal"],i["tax"],i["total"],i["price_variance"],i["status"]) == (
    receipt["receipt_no"],"105.00","21.00","126.00","5.00","RECEIVED"), i
assert call(I, invoice, 409)["result"] == "duplicate_invoice"
after = snapshot()
assert after == dict(received, invoices=1, financial_state=[["RECEIVED",0.0,None]]), after
assert not any(r["receipt_no"] == receipt["receipt_no"] for r in call(I)["receipts"])
invoice_id = i["invoice_id"]
assert type(invoice_id) is int
payment = dict(invoice_id=invoice_id, request_id=str(uuid4()), amount="126.00", paid_on=issued.isoformat())


def allocations():
    return db(f"""SELECT json_build_array(count(*), COALESCE(sum(amount),0))
        FROM purchasing.supplier_payment_allocation WHERE invoice_id={invoice_id}""")


assert call(I + "/pay", payment, 409)["result"] == "invoice_not_approved"
assert snapshot() == after and allocations() == [0, 0]
approval = dict(invoice_id=invoice_id, acknowledge=False)
assert call(I + "/approve", approval, 409)["result"] == "price_difference_needs_review"
assert call(I + "/approve", dict(approval, acknowledge=True))["result"] == "approved"
paid = call(I + "/pay", payment)
assert paid["result"] == "paid" and Decimal(str(paid["balance_due"])) == 0, paid
assert call(I + "/pay", payment) == dict(paid, result="already_paid")
final = snapshot()
assert final == dict(after, financial_state=[["APPROVED", 126.0, final["financial_state"][0][2]]]), final
assert final["financial_state"][0][2] is not None and allocations() == [1, 126]
print("PASS: one receipt -> one stock increase -> one invoice (105.00 + 21.00 VAT) -> approval required -> one 126.00 demo payment, zero balance after replay")
