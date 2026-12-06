"""Goods Receipt screen regression; run via ui/run-local-demo.sh --smoke."""
from concurrent.futures import ThreadPoolExecutor
import json
import os
import subprocess
from urllib.error import HTTPError
from urllib.parse import urlsplit
from urllib.request import ProxyHandler, Request, build_opener

DATABASE = "erp_grad_pr6_integrated_verify"
PSQL = ["psql", "-X", "-w", "-qAt", "-v", "ON_ERROR_STOP=1", "-d", DATABASE]
OPENER = build_opener(ProxyHandler({}))
PAGE = os.environ["ERP_PREVIEW_GOODS_RECEIPT"]
API = PAGE.replace("/goods-receipt", "/api/goods-receipt")


def check(condition, message, actual=None):
    if not condition:
        raise AssertionError(f"{message}: {actual!r}")


def sql(statement):
    return subprocess.check_output(PSQL + ["-c", statement], text=True, timeout=4).strip()


def call(payload=None, *, raw=None, headers=None):
    root = urlsplit(API)
    sent = {"Content-Type": "application/json", "X-ERP-Demo": "1", "Origin": f"http://{root.netloc}"}
    sent.update(headers or {})
    data = raw if raw is not None else (None if payload is None else json.dumps(payload).encode())
    try:
        response = OPENER.open(Request(API, data=data, headers=sent), timeout=7)
    except HTTPError as error:
        response = error
    with response:
        return response.status, json.load(response)


def stock(location, item):
    return float(sql(f"SELECT COALESCE((SELECT quantity_on_hand FROM inventory.stock_balance "
                     f"WHERE location_id={location} AND item_id={item}),0)"))


def movements():
    return int(sql("SELECT count(*) FROM inventory.stock_movement"))


status, options = call()
check(status == 200, "options route", status)
listed = {o["order_no"]: o for o in options["orders"]}
check({"GR-DEMO-PO-1", "GR-DEMO-PO-2"} <= set(listed), "approved demo orders listed", sorted(listed))
check(all(o["status"] in {"APPROVED", "SENT"} for o in options["orders"]), "only open orders listed", listed)
check(not {"GR-DEMO-PO-DRAFT", "GR-DEMO-PO-CANCELLED", "PR6-DEMO-PO"} & set(listed),
      "draft, cancelled and scripted demo orders hidden", sorted(listed))
print("PASS: dropdown lists APPROVED/SENT orders only")

order = listed["GR-DEMO-PO-2"]
line = order["lines"][0]
location = next(l["location_id"] for l in options["locations"] if l["code"] == "WH-BURSA")
base = dict(order_id=order["order_id"], order_line_id=line["order_line_id"], location_id=location,
            accepted_quantity="25", receipt_no="GR-HTTP-TEST-1", delivery_note_no="DN-HTTP-1")
before, moves = stock(location, line["item_id"]), movements()

status, reply = call(base)
check((status, reply["result"]) == (200, "received"), "first receipt posts", reply)
check(stock(location, line["item_id"]) == before + 25, "stock rises by 25", stock(location, line["item_id"]))
status, again = call(base)
check((status, again) == (200, {"result": "already_received", "receipt_id": reply["receipt_id"]}),
      "identical retry is idempotent", again)
with ThreadPoolExecutor(max_workers=4) as pool:
    replies = list(pool.map(lambda _: call(base), range(4)))
check(all(r == (200, again) for r in replies), "parallel retries are idempotent", replies)
check(stock(location, line["item_id"]) == before + 25 and movements() == moves + 1,
      "one movement only", (stock(location, line["item_id"]), movements() - moves))
print("PASS: selected order posts once; retries do not add stock again")

status, conflict = call(dict(base, accepted_quantity="26"))
check((status, conflict["result"]) == (409, "receipt_number_conflict"), "same number, new data", conflict)
status, over = call(dict(base, receipt_no="GR-HTTP-TEST-2", accepted_quantity="1000"))
check((status, over["result"]) == (409, "quantity_exceeds_remaining"), "over-receipt", over)
draft = sql("SELECT order_id||','||order_line_id FROM purchasing.purchase_order JOIN "
            "purchasing.purchase_order_line USING(order_id) WHERE order_no='GR-DEMO-PO-DRAFT'").split(",")
status, rejected = call(dict(base, order_id=int(draft[0]), order_line_id=int(draft[1]), receipt_no="GR-HTTP-DRAFT"))
check((status, rejected["result"]) == (409, "purchase_order_not_open"), "draft order rejected", rejected)
for bad in (dict(base, accepted_quantity=25), dict(base, extra=1), dict(base, receipt_no="x" * 25),
            dict(base, delivery_note_no="")):
    status, invalid = call(bad)
    check((status, invalid["result"]) == (400, "invalid_request"), "malformed form rejected", (bad, invalid))
status, blocked = call(base, headers={"Origin": "http://evil.example"})
check(status == 403, "cross-origin post blocked", blocked)
check(stock(location, line["item_id"]) == before + 25 and movements() == moves + 1, "no extra writes", movements())
print("PASS: conflicts, over-receipt, draft orders and malformed requests leave stock unchanged")
