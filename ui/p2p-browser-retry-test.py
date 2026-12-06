"""Loopback-only regression proxy; withhold one successful POST response per target."""
from http.client import HTTPConnection
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import subprocess
import sys
from threading import Lock
from urllib.parse import urlsplit

DB = "erp_grad_pr6_integrated_verify"
if os.environ.get("ERP_DATABASE") != DB or not os.environ.get("PGHOST", "").startswith("/tmp/erp6ui."):
    raise SystemExit("Use the isolated --browser-retry runner")
targets = {}
for var, prefix in [("ERP_PREVIEW_GOODS_RECEIPT", "goods-receipt"),
                    ("ERP_PREVIEW_SUPPLIER_INVOICE", "supplier-invoice")]:
    url = urlsplit(os.environ[var])
    if url.hostname != "127.0.0.1":
        raise SystemExit("Only local fixtures are allowed")
    targets[prefix] = url.port
sent = {"goods-receipt": [], "supplier-invoice/pay": []}
lock = Lock()


class Proxy(BaseHTTPRequestHandler):
    def send_body(self, status, data, content_type):
        self.send_response(status)
        self.send_header("Content-Type", content_type)
        self.send_header("Cache-Control", "no-store")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def do_GET(self):
        if self.path == "/":
            return self.send_body(200, Path(__file__).with_suffix(".html").read_bytes(), "text/html; charset=utf-8")
        if self.path == "/test-evidence":
            q = """SELECT json_build_object(
             'receipts',(SELECT count(*) FROM purchasing.goods_receipt WHERE delivery_note_no IN ('BROWSER-RETRY-FULL','BROWSER-RETRY-LOST')),
             'movements',(SELECT count(DISTINCT l.movement_id) FROM purchasing.goods_receipt_line l
                        JOIN purchasing.goods_receipt g USING(receipt_id) WHERE g.delivery_note_no IN ('BROWSER-RETRY-FULL','BROWSER-RETRY-LOST')),
             'headers',(SELECT count(*) FROM purchasing.supplier_payment),
             'allocations',(SELECT count(*) FROM purchasing.supplier_payment_allocation),
             'paid',(SELECT paid_amount FROM purchasing.supplier_invoice WHERE invoice_no='BROWSER-RETRY-INV'))"""
            db = json.loads(subprocess.check_output(
                ["psql", "-X", "-w", "-qAt", "-v", "ON_ERROR_STOP=1", "-d", DB, "-c", q], timeout=5))
            with lock:
                data = json.dumps(dict(db=db, sent=sent)).encode()
            return self.send_body(200, data, "application/json")
        self.forward()

    def do_POST(self):
        self.forward()

    def forward(self):
        path = urlsplit(self.path).path
        route = path.removeprefix("/api/").lstrip("/")
        port = targets.get(route.split("/", 1)[0])
        if not port:
            return self.send_error(404)
        host = "127.0.0.1:" + str(port)
        headers = {"Host": host}
        data = None
        if self.command == "POST":
            if self.headers.get("Origin") != f"http://127.0.0.1:{self.server.server_port}":
                return self.send_error(403)
            size = int(self.headers.get("Content-Length", "0"))
            if not 1 <= size <= 2048:
                return self.send_error(400)
            data = self.rfile.read(size)
            headers.update({k: v for k, v in self.headers.items() if k.lower() == "content-type" or k.lower().startswith("x-erp-")})
            headers["Origin"] = f"http://{host}"
        upstream = HTTPConnection(host, timeout=8)
        try:
            upstream.request(self.command, self.path, body=data, headers=headers)
            response = upstream.getresponse()
            payload = response.read()
            if self.command == "POST" and route in sent:
                dto = json.loads(data)
                result = json.loads(payload).get("result")
                with lock:
                    history = sent[route]
                    eligible = route.endswith("/pay") or dto.get("delivery_note_no") == "BROWSER-RETRY-LOST"
                    drop = eligible and result in {"paid", "received"} and not any(x["dropped"] for x in history)
                    history.append(dict(dto=dto, result=result, dropped=drop))
                if drop:
                    # Commit already returned success upstream. Close the browser connection without a response.
                    self.close_connection = True
                    return
            self.send_body(response.status, payload, response.getheader("Content-Type", "application/octet-stream"))
        finally:
            upstream.close()


with ThreadingHTTPServer(("127.0.0.1", int(sys.argv[1])), Proxy) as server:
    print(f"Browser regression: http://127.0.0.1:{server.server_port}/", flush=True)
    server.serve_forever()
