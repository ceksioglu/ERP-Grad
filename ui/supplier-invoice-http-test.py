"""Integration check for the isolated supplier invoice demo."""
import json
import os
from urllib.error import HTTPError
from urllib.parse import urlsplit
from urllib.request import Request, ProxyHandler, build_opener

page = os.environ["ERP_PREVIEW_SUPPLIER_INVOICE"]
site = urlsplit(page)
assert site.hostname == "127.0.0.1"
assert os.environ["ERP_DATABASE"] == "erp_grad_pr6_integrated_verify"
base = f"http://{site.netloc}"
api = base + "/api/supplier-invoice"
opener = build_opener(ProxyHandler({}))


def call(payload=None, expected=200):
    headers = {"Origin": base, "X-ERP-Demo": "1", "Content-Type": "application/json"}
    data = None if payload is None else json.dumps(payload).encode()
    try:
        response = opener.open(Request(api, data=data, headers=headers), timeout=7)
    except HTTPError as err:
        response = err
    with response:
        parsed = json.load(response)
        assert response.status == expected, (response.status, parsed)
        return parsed


for suffix, word in (("", "Supplier invoice"), ("?lang=tr", "Tedarikçi faturası")):
    with opener.open(page + suffix, timeout=5) as res:
        html = res.read().decode()
        assert word in html and 'id="submit"' in html

history = call()["history"]
assert len({r["invoice_id"] for r in history}) == len(history), history
multi = [r for r in history if r["invoice_no"] == "FAT-EGE-2026-0401"]
assert len(multi) == 1 and multi[0]["total"] == "18000.00", multi
lines = multi[0]["match_lines"]
assert len(lines) == 2 and len({r["receipt_line_id"] for r in lines}) == 2, lines
assert all(r["receipt_no"] and r["item_code"] for r in lines), lines

first, second = [r for r in call()["receipts"] if r["receipt_no"] in {"GR-INV-UI-101","GR-INV-UI-102"}]
assert first["receipt_no"] == "GR-INV-UI-101" and second["receipt_no"] == "GR-INV-UI-102"
data = dict(receipt_line_id=first["receipt_line_id"], invoice_no="PUR-HTTP-101", issued_on="2026-12-03",
            due_on="2027-01-02", quantity="2", unit_price="105", tax_rate="20")
out = call(data, 201)
assert out["result"] == "recorded"
inv = out["invoice"]
assert (inv["status"], inv["subtotal"], inv["tax"], inv["total"]) == ("RECEIVED", "210.00", "42.00", "252.00"), inv
assert (inv["order_no"],inv["receipt_no"],inv["quantity_variance"],inv["price_variance"],inv["amount_variance"]) == (
    "PO-INV-UI-101","GR-INV-UI-101","-1.000","5.00","-90.00"), inv
snapshot = call()
saved, = [row for row in snapshot["history"] if row["invoice_id"] == inv["invoice_id"]]
assert saved["total"] == inv["total"] and saved["has_price_variance"]
assert len(saved["match_lines"]) == 1 and saved["match_lines"][0]["receipt_no"] == inv["receipt_no"]
assert next(row for row in snapshot["receipts"] if row["receipt_line_id"]==first["receipt_line_id"])["available"] == "1.000"
assert call(dict(data,quantity="1"),409)["result"] == "duplicate_invoice"
assert call(dict(data,invoice_no="PUR-HTTP-102"),409)["result"] == "overbilling"
assert call(dict(data,invoice_no="PUR-HTTP-103",receipt_line_id=2147483646),404)["result"] == "receipt_not_available"
assert snapshot == call()
print("PASS: supplier invoice UI routes, two receipts, exact totals and one entry per invoice with all matching lines and correct variance; failed forms make no changes")
