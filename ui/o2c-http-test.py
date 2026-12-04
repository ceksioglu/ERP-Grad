"""O2C repeat-shipment regression; run via ui/run-local-demo.sh --test-o2c."""
from concurrent.futures import ThreadPoolExecutor
from contextlib import contextmanager
from pathlib import Path
import json
import os
import re
import subprocess
from threading import Barrier
from time import monotonic, sleep
from urllib.error import HTTPError
from urllib.parse import urlsplit
from urllib.request import ProxyHandler, Request, build_opener
from uuid import uuid4

DATABASE = "erp_grad_pr6_integrated_verify"
PSQL = ["psql", "-X", "-w", "-qAt", "-v", "ON_ERROR_STOP=1", "-d", DATABASE]
OPENER = build_opener(ProxyHandler({}))


def check(condition, message, actual=None):
    if not condition:
        raise AssertionError(f"{message}: {actual!r}")


def sql(statement):
    return subprocess.check_output(PSQL + ["-c", statement], text=True, timeout=4).strip()


def request(url, payload=None, *, expected_status=200):
    root = urlsplit(url)
    headers = {
        "Content-Type": "application/json",
        "X-ERP-Demo": "1",
        "Origin": f"http://{root.netloc}",
    }
    data = None if payload is None else json.dumps(payload).encode()
    try:
        response = OPENER.open(Request(url, data=data, headers=headers), timeout=7)
    except HTTPError as error:
        response = error
    with response:
        check(response.status == expected_status, f"expected HTTP {expected_status}", response.status)
        return json.load(response)


def wait_for(query, expected, description, seconds=2.2):
    deadline = monotonic() + seconds
    while monotonic() < deadline:
        actual = sql(query)
        if actual == expected:
            return
        sleep(0.02)
    raise AssertionError(f"{description}: expected {expected}, got {actual}")


@contextmanager
def hold_token(token):
    # Hold the real application lock until both independent HTTP requests are
    # queued on that same lock. The test cannot pass as two sequential requests.
    app_name = "o2c-regression-" + token
    env = dict(os.environ, PGAPPNAME=app_name)
    proc = subprocess.Popen(PSQL, stdin=subprocess.PIPE, stdout=subprocess.DEVNULL, env=env, text=True)
    held = f"""
        SELECT l.database, l.classid, l.objid, l.objsubid
        FROM pg_locks l JOIN pg_stat_activity a USING(pid)
        WHERE l.locktype='advisory' AND l.granted AND a.application_name='{app_name}'
    """
    try:
        proc.stdin.write(
            f"BEGIN;\nSELECT pg_advisory_xact_lock(hashtextextended('demo-o2c:{token}',0));\n"
        )
        proc.stdin.flush()
        wait_for(f"SELECT count(*) FROM ({held}) h", "1", "test lock acquired")
        yield held
    finally:
        try:
            proc.communicate("ROLLBACK;\n", timeout=3)
        except subprocess.TimeoutExpired:
            proc.kill()
            proc.communicate()


def main():
    base = os.environ["ERP_PREVIEW_O2C"].removesuffix("/o2c")
    check(re.fullmatch(r"http://127\.0\.0\.1:\d+", base), "non-local API refused", base)
    host = Path(os.environ.get("PGHOST", ""))
    check(
        os.environ.get("ERP_DATABASE") == DATABASE and host.is_absolute()
        and host.name == "socket" and host.parent.name.startswith("erp6ui."),
        "use the isolated test launcher", host,
    )
    check(sql("SELECT CASE WHEN inet_server_addr() IS NULL THEN current_database() END") == DATABASE,
          "wrong PostgreSQL instance")

    model = request(base + "/api/o2c")
    line = int(next(row["order_line_id"] for row in model["lines"]
                    if row["order_no"] == "O2C-UI-101" and row["line_no"] == 1))
    location = int(sql("SELECT location_id FROM inventory.stock_location WHERE location_code='O2C-UI-A'"))
    item = int(next(row["item_id"] for row in model["lines"] if row["order_line_id"] == line))

    def snapshot():
        return json.loads(sql(f"""
            SELECT json_build_object(
              'balance', (SELECT quantity_on_hand FROM inventory.stock_balance
                          WHERE item_id={item} AND location_id={location}),
              'shipped', (SELECT shipped_quantity FROM sales.sales_order_line WHERE order_line_id={line}),
              'movements', ARRAY(SELECT movement_id FROM inventory.stock_movement
                          WHERE item_id={item} AND location_id={location}
                          AND movement_type='SALE_ISSUE' ORDER BY movement_id),
              'shipments', ARRAY(SELECT movement_id FROM sales.shipment
                          WHERE order_line_id={line} ORDER BY movement_id),
              'requests', coalesce((SELECT json_object_agg(token::text,movement_id)
                          FROM demo_o2c.requests WHERE line_id={line}), '{{}}'::json)
            )
        """))

    def post(payload, *, expected_status=200):
        return request(base + "/api/o2c/ship", payload, expected_status=expected_status)

    def verify_post(result, token, quantity, previous):
        check(result["result"] == "shipped", "first request not posted", result)
        reference = result["reference"]
        check(re.fullmatch(r"O2CUI-\d+", reference), "bad shipment reference", reference)
        movement = int(reference.removeprefix("O2CUI-"))
        expected = {
            "balance": previous["balance"] - quantity,
            "shipped": previous["shipped"] + quantity,
            "movements": sorted(previous["movements"] + [movement]),
            "shipments": sorted(previous["shipments"] + [movement]),
            "requests": previous["requests"] | {token: movement},
        }
        observed = snapshot()
        check(observed == expected, "shipment wrote more or less than one linked movement, shipment and request", observed)
        return observed

    initial = snapshot()
    check(initial == {"balance": 5, "shipped": 0, "movements": [], "shipments": [], "requests": {}},
          "synthetic baseline is not clean", initial)
    sequential = {"token": str(uuid4()), "line": line, "warehouse": location, "quantity": "2"}
    first = post(sequential)
    after_first = verify_post(first, sequential["token"], 2, initial)

    # One unit would fit both remaining stock (3) and the order line (2).
    # This request must be rejected because the existing token already shipped two.
    conflict = post(dict(sequential, quantity="1"), expected_status=409)
    check(conflict == {"result": "token_conflict"}, "new payload did not conflict with used token", conflict)
    after_conflict = snapshot()
    check(after_conflict == after_first, "conflict changed stock or shipment records", after_conflict)
    print("PASS: same token with a different valid quantity returned HTTP 409 and changed no shipment state")

    replay = post(sequential)
    check(replay == {"result": "already_shipped", "reference": first["reference"]},
          "sequential replay returned a different outcome/reference", replay)
    check(snapshot() == after_first, "sequential replay changed stock or shipment records", snapshot())
    print("PASS: sequential same-token replay left stock at 3 and wrote no second movement, shipment or request")

    race = dict(sequential, token=str(uuid4()), quantity="1")
    ready = Barrier(3, timeout=6)

    def contender():
        ready.wait()
        return post(race)

    with ThreadPoolExecutor(max_workers=2) as pool:
        with hold_token(race["token"]) as held:
            results = [pool.submit(contender) for _ in range(2)]
            ready.wait()
            wait_for(f"""
                SELECT count(*) FROM pg_locks w JOIN ({held}) h USING(database,classid,objid,objsubid)
                WHERE w.locktype='advisory' AND NOT w.granted
            """, "2", "two HTTP requests concurrently waiting on the token")
        responses = [future.result() for future in results]
    responses.sort(key=lambda value: value["result"])
    replay, new = responses
    check(replay == {"result": "already_shipped", "reference": new["reference"]},
          "concurrent responses did not share a reference", responses)
    verify_post(new, race["token"], 1, after_first)
    print("PASS: two synchronized same-token requests wrote one movement, shipment and request; stock fell from 3 to 2 once")


if __name__ == "__main__":
    main()
