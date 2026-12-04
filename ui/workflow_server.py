"""Local-only PR #6 stock workflow, backed by an isolated seeded PostgreSQL copy."""
import argparse
import json
import os
from pathlib import Path
import subprocess
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

ROOT = Path(__file__).resolve().parent
DBS = {"erp_grad_pr6_stock_demo", "erp_grad_pr6_stock_verify", 'erp_grad_pr6_integrated_demo', 'erp_grad_pr6_integrated_verify'}
STATUS = "SELECT row_to_json(s) FROM demo_stock.status s"
ACTIONS = {"/api/workflow/receive": "receive", "/api/workflow/ship": "ship"}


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
        if self.path != "/api/workflow":
            return self.reply_json(404, {"error": "not_found"})
        try:
            state = psql_json(["-c", STATUS])
            state["can_receive"] = self.server.receipt_sql.is_file()
            return self.reply_json(200, state)
        except (subprocess.SubprocessError, OSError, ValueError):
            return self.reply_json(503, {"error": "unavailable"})

    def do_POST(self):
        host = self.headers.get("Host", "")
        if (not self.local_host() or self.headers.get("Origin") != "http://" + host
                or self.headers.get("X-ERP-Demo") != "1"
                or self.headers.get("Content-Length") not in (None, "0")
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
