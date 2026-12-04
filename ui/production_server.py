"""Loopback-only start and complete actions for one synthetic production order."""
import argparse
from http.server import ThreadingHTTPServer
from html import escape
import json
import os
import subprocess
from urllib.parse import urlsplit

from server import Handler, ROOT, read_view

DBS = {"erp_grad_pr6_integrated_demo", "erp_grad_pr6_integrated_verify",
       "erp_grad_pr6_manufacturing_demo", "erp_grad_pr6_manufacturing_verify"}
API = "/api/production-operations"
ACTIONS = {API + "/start": "start", API + "/complete": "complete"}
OK = {"started", "completed", "already_started", "already_completed"}


class ProductionHandler(Handler):
    def local(self):
        return self.headers.get("Host") in {f"127.0.0.1:{self.server.server_port}",
                                            f"localhost:{self.server.server_port}"}

    def reply(self, code, obj):
        return self.respond(code, json.dumps(obj, ensure_ascii=False).encode(),
                            "application/json; charset=utf-8")

    def do_GET(self):
        if not self.local():
            return self.reply(403, {"result": "forbidden"})
        path = urlsplit(self.path).path
        if path in {"/", "/production-operations"}:
            page = (ROOT / "production-operations.html").read_text(encoding="utf-8")
            home = escape(os.environ.get("ERP_PREVIEW_HOME", "http://127.0.0.1:48900"), quote=True)
            return self.respond(200, page.replace("__PREVIEW_HOME__", home).encode("utf-8"),
                                "text/html; charset=utf-8")
        if path == API:
            try:
                return self.reply(200, read_view("SELECT * FROM demo_production.status")[0])
            except (subprocess.SubprocessError, OSError, ValueError, IndexError):
                return self.reply(503, {"result": "unavailable"})
        return self.reply(404, {"result": "not_found"})

    def do_POST(self):
        db = os.environ.get("ERP_DATABASE")
        if (db not in DBS or not self.local()
                or self.headers.get("Origin") != "http://" + self.headers.get("Host", "")
                or self.headers.get("X-ERP-Demo") != "1"
                or self.headers.get("Content-Length") not in (None, "0")
                or self.headers.get("Transfer-Encoding") is not None):
            return self.reply(403, {"result": "forbidden"})
        action = ACTIONS.get(self.path)
        if action is None:
            return self.reply(404, {"result": "not_found"})
        env = dict(os.environ, PGOPTIONS="-c statement_timeout=4000", PGCONNECT_TIMEOUT="3")
        try:
            cmd = [os.environ.get("ERP_PSQL", "psql"), "-X", "-w", "-qAt", "-v", "ON_ERROR_STOP=1",
                   "-v", "VERBOSITY=verbose", "-v", f"action={action}", "-d", db,
                   "-f", str(ROOT / "production-operations.sql")]
            stdout = subprocess.run(cmd, env=env, capture_output=True, check=True, text=True, timeout=6).stdout
            data = json.loads(stdout)
            return self.reply(200 if data["result"] in OK else 409, data)
        except subprocess.CalledProcessError as exc:
            if "23514" in exc.stderr and "stock_not_negative" in exc.stderr:
                return self.reply(409, {"result": "low_stock"})
            self.log_error("Production transaction rolled back.")
            return self.reply(503, {"result": "unavailable"})
        except (subprocess.SubprocessError, OSError, ValueError, KeyError):
            return self.reply(503, {"result": "unavailable"})


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--port", type=int, default=48904)
    args = parser.parse_args()
    if os.environ.get("ERP_DATABASE") not in DBS:
        parser.error("Select a dedicated production demo database")
    with ThreadingHTTPServer(("127.0.0.1", args.port), ProductionHandler) as server:
        server.serve_forever()
