"""Local-only PR #6 stock workflow, backed by an isolated seeded PostgreSQL copy."""
import argparse
from html import escape
from hashlib import sha256
from urllib.parse import urlsplit
import json
import os
import re
from pathlib import Path
import subprocess
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

ROOT = Path(__file__).resolve().parent
DBS = {"erp_grad_pr6_stock_demo", "erp_grad_pr6_stock_verify", 'erp_grad_pr6_integrated_demo', 'erp_grad_pr6_integrated_verify'}
STATUS = "SELECT row_to_json(s) FROM demo_stock.status s"
ACTIONS = {"/api/workflow/receive": "receive", "/api/workflow/ship": "ship"}
# Goods Receipt screen: open purchase-order lines, locations and stock for the dropdowns.
# PR6-DEMO-PO stays reserved for the scripted receive-8/ship-5 walkthrough on /workflow.
RECEIPT_OPTIONS = """
SELECT json_build_object(
 'receiver', (SELECT json_build_object('employee_id', employee_id, 'name', first_name || ' ' || last_name)
              FROM core.employee WHERE employee_no = 'E-0004'),
 'today', CURRENT_DATE,
 'orders', COALESCE((
   SELECT json_agg(o ORDER BY o.order_no) FROM (
     SELECT po.order_id, po.order_no, po.status, po.ordered_on, s.supplier_name,
            json_agg(json_build_object(
              'order_line_id', pol.order_line_id, 'line_no', pol.line_no,
              'item_id', i.item_id, 'item_code', i.item_code, 'item_name', i.item_name,
              'unit', i.unit_code, 'allows_fractions', u.allows_fractions,
              'ordered', pol.quantity, 'received', pol.received_quantity,
              'remaining', pol.quantity - pol.received_quantity) ORDER BY pol.line_no) AS lines
     FROM purchasing.purchase_order po
     JOIN core.supplier s USING (supplier_id)
     JOIN purchasing.purchase_order_line pol USING (order_id)
     JOIN core.item i USING (item_id)
     JOIN core.unit_of_measure u ON u.unit_code = i.unit_code
     WHERE po.status IN ('APPROVED', 'SENT') AND po.ordered_on <= CURRENT_DATE
       AND pol.quantity > pol.received_quantity
       AND po.order_no <> 'PR6-DEMO-PO'
     GROUP BY po.order_id, s.supplier_name) o), '[]'),
 'locations', (SELECT json_agg(json_build_object('location_id', location_id, 'code', location_code,
                                                 'name', location_name) ORDER BY location_id)
               FROM inventory.stock_location),
 'stock', COALESCE((SELECT json_agg(json_build_object('location_id', location_id, 'item_id', item_id,
                                                      'on_hand', quantity_on_hand))
                    FROM inventory.stock_balance), '[]'),
 'recent', COALESCE((
   SELECT json_agg(r ORDER BY r.receipt_id DESC) FROM (
     SELECT gr.receipt_id, gr.receipt_no, po.order_no, i.item_code, l.accepted_quantity AS quantity,
            sl.location_code, gr.received_on, 'MOV-' || l.movement_id AS movement
     FROM purchasing.goods_receipt gr
     JOIN purchasing.purchase_order po USING (order_id)
     JOIN purchasing.goods_receipt_line l USING (receipt_id)
     JOIN core.item i ON i.item_id = l.item_id
     JOIN inventory.stock_location sl ON sl.location_id = l.location_id
     ORDER BY gr.receipt_id DESC LIMIT 8) r), '[]'))
"""
RECEIPT_FIELDS = {"order_id": int, "order_line_id": int, "location_id": int,
                  "accepted_quantity": str, "receipt_no": str, "delivery_note_no": str}
REFERENCE = re.compile(r"[A-Za-z0-9][A-Za-z0-9 ./_-]*")
QUANTITY = re.compile(r"[0-9]{1,9}(\.[0-9]{1,3})?")


def receipt_params(body, receiver, today):
    """Check the shape of a posted form. post_receipt.sql still applies every business rule."""
    data = json.loads(body)
    if not isinstance(data, dict) or set(data) != set(RECEIPT_FIELDS):
        raise ValueError("fields")
    for key, kind in RECEIPT_FIELDS.items():
        if type(data[key]) is not kind:
            raise ValueError(key)
    if not (QUANTITY.fullmatch(data["accepted_quantity"])
            and REFERENCE.fullmatch(data["receipt_no"]) and len(data["receipt_no"]) <= 24
            and REFERENCE.fullmatch(data["delivery_note_no"]) and len(data["delivery_note_no"]) <= 50):
        raise ValueError("format")
    return dict(data, received_by=receiver, received_on=today)


def receipt_demo_instance():
    # The runner creates a fresh socket directory for each isolated demo database.
    identity = "\0".join(os.environ.get(k, "") for k in ("PGHOST", "PGPORT", "ERP_DATABASE"))
    return sha256(identity.encode()).hexdigest()


def psql_json(extra):
    env = dict(os.environ, PGCONNECT_TIMEOUT="3")
    env["PGOPTIONS"] = "-c statement_timeout=3500"
    cmd = [os.getenv("ERP_PSQL", "psql"), "-X", "-w", "-qAt", "-v", "ON_ERROR_STOP=1",
           "-d", os.environ["ERP_DATABASE"], *extra]
    result = subprocess.run(cmd, env=env, capture_output=True, text=True, check=True, timeout=6)
    return json.loads(result.stdout.strip())


class StockHandler(BaseHTTPRequestHandler):
    def local_host(self):
        return self.headers.get("Host") in {f"127.0.0.1:{self.server.server_port}", f"localhost:{self.server.server_port}"}

    def respond(self, code, body, kind):
        self.send_response(code)
        self.send_header("Content-Type", kind)
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        self.send_header("X-Content-Type-Options", "nosniff")
        self.end_headers()
        self.wfile.write(body)

    def reply_json(self, code, obj):
        self.respond(code, json.dumps(obj, ensure_ascii=False).encode(), "application/json; charset=utf-8")

    def do_GET(self):
        if not self.local_host():
            return self.reply_json(403, {"error": "local_only"})
        if self.path in {"/", "/workflow"}:
            return self.respond(200, (ROOT / "workflow.html").read_bytes(), "text/html; charset=utf-8")
        if urlsplit(self.path).path == "/goods-receipt":
            invoice_url = os.environ.get("ERP_PREVIEW_SUPPLIER_INVOICE", "")
            parsed = urlsplit(invoice_url)
            if (parsed.scheme != "http" or parsed.hostname not in {"127.0.0.1", "localhost"}
                    or parsed.path != "/supplier-invoice" or parsed.username is not None
                    or parsed.password is not None or parsed.query or parsed.fragment):
                invoice_url = ""
            html = (ROOT / "goods-receipt.html").read_text(encoding="utf-8")
            html = html.replace("__INVOICE_URL__", escape(invoice_url, quote=True))
            return self.respond(200, html.replace("__DEMO_INSTANCE__", receipt_demo_instance()).encode(),
                                "text/html; charset=utf-8")
        if self.path == "/api/goods-receipt":
            try:
                return self.reply_json(200, psql_json(["-c", RECEIPT_OPTIONS]))
            except (subprocess.SubprocessError, OSError, ValueError):
                return self.reply_json(503, {"error": "unavailable"})
        if self.path != "/api/workflow":
            return self.reply_json(404, {"error": "not_found"})
        try:
            state = psql_json(["-c", STATUS])
            state["can_receive"] = self.server.receipt_sql.is_file()
            return self.reply_json(200, state)
        except (subprocess.SubprocessError, OSError, ValueError):
            return self.reply_json(503, {"error": "unavailable"})

    def post_goods_receipt(self):
        """Receive one accepted purchase-order line chosen on the Goods Receipt screen."""
        if (self.headers.get("Content-Type") != "application/json"
                or not (self.headers.get("Content-Length") or "").isdigit()
                or not 0 < int(self.headers["Content-Length"]) <= 2048):
            return self.reply_json(400, {"result": "invalid_request"})
        body = self.rfile.read(int(self.headers["Content-Length"]))
        instance = self.headers.get("X-ERP-Demo-Instance")
        if instance is not None and instance != receipt_demo_instance():
            return self.reply_json(409, {"result": "demo_restarted"})
        if not self.server.receipt_sql.is_file():
            return self.reply_json(503, {"result": "receipt_pending"})
        try:
            options = psql_json(["-c", "SELECT json_build_object('receiver', employee_id, 'today', CURRENT_DATE) "
                                       "FROM core.employee WHERE employee_no = 'E-0004'"])
            params = receipt_params(body, options["receiver"], options["today"])
        except (ValueError, KeyError, TypeError):
            return self.reply_json(400, {"result": "invalid_request"})
        except (subprocess.SubprocessError, OSError):
            return self.reply_json(503, {"result": "unavailable"})
        try:
            flags = [v for k, value in params.items() for v in ("-v", f"{k}={value}")]
            reply = psql_json([*flags, "-f", str(self.server.receipt_sql)])
        except (subprocess.SubprocessError, OSError, ValueError):
            return self.reply_json(503, {"result": "unavailable"})
        result = {"posted": "received", "already_posted": "already_received"}.get(
            reply.get("status"), reply.get("reason", "receipt_rejected"))
        ok = result in {"received", "already_received"}
        return self.reply_json(200 if ok else 409, {"result": result, "receipt_id": reply.get("receipt_id")})

    def do_POST(self):
        host = self.headers.get("Host", "")
        if (not self.local_host() or self.headers.get("Origin") != "http://" + host
                or self.headers.get("X-ERP-Demo") != "1"
                or self.headers.get("Transfer-Encoding") is not None):
            return self.reply_json(403, {"error": "local_same_origin_only"})
        if self.path == "/api/goods-receipt":
            return self.post_goods_receipt()
        if (self.headers.get("Content-Length") not in (None, "0")
                or self.headers.get("Transfer-Encoding") is not None):
            return self.reply_json(403, {"error": "local_same_origin_only"})
        action = ACTIONS.get(self.path)
        if not action:
            return self.reply_json(404, {"error": "not_found"})
        try:
            if action == "receive":
                if not self.server.receipt_sql.is_file():
                    return self.reply_json(503, {"result": "receipt_pending"})
                state = psql_json(["-c", STATUS])
                params = {key: state[key] for key in ("order_id", "location_id", "received_by", "received_on",
                                                       "receipt_no", "delivery_note_no")}
                params.update(order_line_id=state["po_line"], accepted_quantity=state["ordered"])
                flags = [v for k, value in params.items() for v in ("-v", f"{k}={value}")]
                reply = psql_json([*flags, "-f", str(self.server.receipt_sql)])
                status = {"posted": "received", "already_posted": "already_received"}.get(
                    reply["status"], reply.get("reason", "receipt_rejected"))
            else:
                status = psql_json(["-f", str(ROOT / "stock-demo-ship.sql")])["status"]
            ok = status in {"received", "already_received", "shipped", "already_shipped"}
            return self.reply_json(200 if ok else 409, {"result": status})
        except (subprocess.SubprocessError, OSError, ValueError, KeyError):
            return self.reply_json(503, {"error": "transaction_failed"})


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--port", type=int, default=48775)
    parser.add_argument("--receipt-sql", type=Path, default=ROOT.parent / "backend" / "p2p" / "post_receipt.sql")
    args = parser.parse_args()
    if os.environ.get("ERP_DATABASE") not in DBS:
        parser.error("Set ERP_DATABASE to an isolated PR6 stock demo database")
    with ThreadingHTTPServer(("127.0.0.1", args.port), StockHandler) as server:
        server.receipt_sql = args.receipt_sql
        server.serve_forever()
