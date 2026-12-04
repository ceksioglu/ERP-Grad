"""Loopback-only transactional practice on explicitly named H2R clones."""
import argparse
from datetime import date
from http.server import ThreadingHTTPServer
import json
import os
import re
import subprocess

from urllib.parse import urlsplit
from server import Handler, ROOT, read_view

DATABASES = {"erp_grad_pr6_h2r_demo", "erp_grad_pr6_h2r_verify", 'erp_grad_pr6_integrated_demo', 'erp_grad_pr6_integrated_verify'}


class H2RHandler(Handler):
    def local_host(self):
        return self.headers.get("Host") in (
            f"127.0.0.1:{self.server.server_port}", f"localhost:{self.server.server_port}"
        )

    def reply_json(self, code, data):
        return self.respond(code, json.dumps(data, ensure_ascii=False).encode(), "application/json; charset=utf-8")

    def do_GET(self):
        path = urlsplit(self.path).path
        if not self.local_host():
            return self.reply_json(403, {"error": "local_only"})
        if path in ("/", "/h2r"):
            return self.serve_page("h2r")
        if path == "/api/h2r":
            try:
                return self.reply_json(200, read_view("SELECT * FROM demo_h2r.model")[0])
            except (subprocess.SubprocessError, OSError, ValueError, IndexError):
                return self.reply_json(503, {"error": "unavailable"})
        return self.reply_json(404, {"error": "not_found"})

    def do_POST(self):
        if not self.local_host() or self.headers.get("Origin") != "http://" + self.headers.get("Host", ""):
            return self.reply_json(403, {"error": "local_only"})
        if self.path != "/api/h2r/assign":
            return self.reply_json(404, {"error": "not_found"})
        if (self.headers.get("X-ERP-Demo") != "1" or self.headers.get("Transfer-Encoding")
                or self.headers.get_content_type() != "application/json"):
            return self.reply_json(403, {"error": "invalid_request"})
        try:
            n = int(self.headers.get("Content-Length", "0"))
            if not 1 <= n <= 1024:
                raise ValueError()
            data = json.loads(self.rfile.read(n))
            if not isinstance(data, dict) or data.keys() != {"employee", "department", "position", "manager", "date"}:
                raise ValueError()
            e, d, p, m = (data[k] for k in ("employee", "department", "position", "manager"))
            for value, limit in ((e, 2**31), (d, 2**31), (p, 2**31)):
                if type(value) is not int or not 0 < value < limit:
                    raise ValueError()
            if m is not None and (type(m) is not int or not 0 < m < 2**31):
                raise ValueError()
            day = data["date"]
            if not isinstance(day, str) or not re.fullmatch(r"\d{4}-\d{2}-\d{2}", day, re.ASCII):
                raise ValueError()
            day = date.fromisoformat(day).isoformat()
        except (ValueError, UnicodeError):
            return self.reply_json(400, {"error": "invalid_request"})
        db = os.environ.get("ERP_DATABASE")
        if db not in DATABASES:
            return self.reply_json(403, {"error": "demo_only"})
        env = dict(os.environ, PGOPTIONS="-c default_transaction_read_only=off -c statement_timeout=3500", PGCONNECT_TIMEOUT="3")
        try:
            args = [os.environ.get("ERP_PSQL","psql"),"-X","-w","-qAt","-v","ON_ERROR_STOP=1","-d",db,
                    "-v",f"employee={e}", "-v",f"department={d}", "-v",f"position={p}",
                    "-v",f"manager={m if m is not None else 0}", "-v",f"day={day}", "-f", str(ROOT / "h2r-assign.sql")]
            result = subprocess.run(args, env=env, capture_output=True, text=True, check=True, timeout=5).stdout.strip()
            if result == "assigned":
                return self.reply_json(200, {"result": result})
            if result in {"date_order", "manager_date", "employee_date", "invalid_selection"}:
                return self.reply_json(409, {"error": result})
            if result == "demo_only":
                return self.reply_json(403, {"error": result})
            return self.reply_json(503, {"error": "unavailable"})
        except subprocess.CalledProcessError as exc:
            self.log_error("H2R assignment transaction failed: %s", exc.stderr.strip())
            return self.reply_json(503, {"error": "unavailable"})
        except (OSError, subprocess.TimeoutExpired):
            return self.reply_json(503, {"error": "unavailable"})


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--port", type=int, default=48769)
    args = parser.parse_args()
    if os.environ.get("ERP_DATABASE") not in DATABASES:
        parser.error("Set ERP_DATABASE to an isolated H2R demo database")
    server = ThreadingHTTPServer(("127.0.0.1", args.port), H2RHandler)
    server.serve_forever()
