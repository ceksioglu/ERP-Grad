"""Exercise the seeded rehearsal invoice on a throwaway server, never on the live demo."""
import json
import os
from urllib.error import HTTPError
from urllib.parse import urlsplit
from urllib.request import ProxyHandler, Request, build_opener
from uuid import uuid4

assert os.environ.get("ERP_DATABASE") == "erp_grad_pr6_integrated_verify"
assert os.environ.get("PGHOST", "").startswith("/tmp/erp6ui.")
url = urlsplit(os.environ["ERP_PREVIEW_SUPPLIER_INVOICE"])
assert url.hostname == "127.0.0.1"
origin = f"http://{url.netloc}"
api = origin + "/api/supplier-invoice"
opener = build_opener(ProxyHandler({}))


def request(path="", data=None, status=200):
    req = Request(api + path, data=None if data is None else json.dumps(data).encode(),
                  headers={"Origin": origin, "Content-Type": "application/json", "X-ERP-Demo": "1"})
    try:
        response = opener.open(req, timeout=8)
    except HTTPError as error:
        response = error
    with response:
        result = json.load(response)
        assert response.status == status, (response.status, result)
        return result


def invoice():
    rows = [i for i in request()["history"] if i["invoice_no"] == "PUR-JURY-126"]
    assert len(rows) == 1, rows
    return rows[0]


start = invoice()
assert (start["order_no"], start["status"]) == ("PO-JURY-126", "RECEIVED"), start
line, = start["match_lines"]
assert line["receipt_no"] == "GR-JURY-126", line
assert (start["subtotal"], start["tax"], start["total"], start["paid"], start["balance_due"]) == (
    "105.00", "21.00", "126.00", "0.00", "126.00"), start
assert not start["has_price_variance"]
payment = dict(invoice_id=start["invoice_id"], request_id=str(uuid4()), amount="40.00", paid_on="2026-12-06")
assert request("/pay", payment, status=409)["result"] == "invoice_not_approved"
assert invoice() == start
assert request("/approve", dict(invoice_id=start["invoice_id"], acknowledge=False))["result"] == "approved"
paid = request("/pay", payment)
assert paid["result"] == "paid" and paid["balance_due"] == 86, paid
assert request("/pay", payment) == dict(paid, result="already_paid")
end = invoice()
assert (end["status"], end["paid"], end["balance_due"]) == ("APPROVED", "40.00", "86.00"), end
print("PASS: PUR-JURY-126 starts unapproved; rejects payment; approval permits one 40 TRY entry; replay leaves 86 TRY due")
