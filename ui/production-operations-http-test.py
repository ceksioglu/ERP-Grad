"""Read-and-write verification for a fresh isolated synthetic production fixture."""
from concurrent.futures import ThreadPoolExecutor
import json
import os
from threading import Barrier
from urllib.error import HTTPError
from urllib.parse import urlsplit
from urllib.request import Request, urlopen

BASE = os.environ.get("ERP_PREVIEW_PRODUCTION_OPS", "http://127.0.0.1:48904/production-operations")
url = urlsplit(BASE)
assert (url.scheme == "http" and url.hostname in {"127.0.0.1", "localhost"}
        and url.path == "/production-operations" and not url.username), BASE
ORIGIN = f"{url.scheme}://{url.netloc}"
API = ORIGIN + "/api/production-operations"


def request(action=None, origin=ORIGIN):
    if action:
        query = Request(API + "/" + action, method="POST", headers={"Origin": origin, "X-ERP-Demo": "1"})
    else:
        query = Request(API)
    try:
        with urlopen(query, timeout=10) as r:
            return r.code, json.load(r)
    except HTTPError as r:
        return r.code, json.load(r)


def read():
    code, state = request()
    assert code == 200, state
    return state


def balance(state):
    return {x["item_code"]: (x["stock"], x["issued"]) for x in state["materials"]}


def simultaneous(action, first, replay):
    gate = Barrier(4)

    def one(_):
        gate.wait(5)
        code, data = request(action)
        assert code == 200, data
        return data["result"]

    with ThreadPoolExecutor(max_workers=4) as pool:
        results = list(pool.map(one, range(4)))
    assert results.count(first) == 1 and results.count(replay) == 3, results


with urlopen(BASE, timeout=5) as response:
    page = response.read()
    assert b"Start and issue materials" in page and b"Complete and receive goods" in page
initial = read()
assert (initial["order_no"], initial["status"], initial["plan_status"]) == ("PR6-MFG-ORDER", "RELEASED", "APPROVED"), initial
assert balance(initial) == {"DEMO-FITTING": (8, 0), "DEMO-FRAME": (6, 0)}, initial
assert initial["finished_stock"] == initial["received_quantity"] == 0 and not initial["movements"] and not initial["serials"], initial
assert request("start", "https://example.invalid") == (403, {"result": "forbidden"})
assert request("complete") == (409, {"result": "order_not_started"})
assert read() == initial
print("PASS: production page and fresh fixture; complete-before-start and foreign Origin leave no changes")

simultaneous("start", "started", "already_started")
started = read()
assert started["status"] == "IN_PROGRESS" and started["operations"][0]["status"] == "IN_PROGRESS", started
assert balance(started) == {"DEMO-FITTING": (5, 3), "DEMO-FRAME": (4, 2)}, started
assert started["finished_stock"] == started["received_quantity"] == 0 and len(started["movements"]) == 2, started
assert {m["kind"] for m in started["movements"]} == {"PROD_ISSUE"}, started
print("PASS: four parallel start requests post one issue per material, reducing frames 6→4 and fittings 8→5")

simultaneous("complete", "completed", "already_completed")
completed = read()
assert completed["status"] == "COMPLETED" and completed["operations"][0]["status"] == "COMPLETED", completed
assert completed["finished_stock"] == completed["received_quantity"] == 1 and len(completed["serials"]) == 1, completed
assert balance(completed) == balance(started) and len(completed["movements"]) == 3, completed
assert completed["movements"][:2] == started["movements"] and completed["movements"][-1]["kind"] == "PROD_RECEIPT", completed
assert request("start") == (200, {"result": "already_completed", "order_status": "COMPLETED"})
assert read() == completed
print("PASS: four parallel completion requests post one finished stock receipt and one serial; no second material issue or reopening")
