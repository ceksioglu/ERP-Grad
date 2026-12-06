"""Supplier invoice UI for the isolated local demo; no approvals or payments."""
import argparse
import json
import os
import re
import subprocess
from datetime import date
from http.server import ThreadingHTTPServer
from urllib.parse import urlsplit

from server import Handler, ROOT, read_view

DEMO_DBS = {"erp_grad_pr6_integrated_demo", "erp_grad_pr6_integrated_verify"}
RECEIPTS = """
SELECT r.receipt_line_id, g.receipt_no, o.order_no, s.supplier_name, o.currency_code,
       i.item_code, r.accepted_quantity::text AS accepted,
       (r.accepted_quantity-r.billed_quantity)::text AS available, l.unit_price::text AS order_price
FROM purchasing.goods_receipt_line r JOIN purchasing.goods_receipt g USING(receipt_id)
JOIN purchasing.purchase_order o ON o.order_id=r.order_id
JOIN purchasing.purchase_order_line l ON l.order_line_id=r.order_line_id
JOIN core.supplier s ON s.supplier_id=o.supplier_id JOIN core.item i ON i.item_id=r.item_id
WHERE g.receipt_no IN ('GR-INV-UI-101','GR-INV-UI-102') AND r.accepted_quantity>r.billed_quantity
ORDER BY g.receipt_no, r.line_no
"""
HISTORY = """
SELECT a.invoice_no, a.invoice_status AS status,a.order_no,a.receipt_no,a.currency_code AS currency,
       i.subtotal_amount::text AS subtotal,i.tax_amount::text AS tax,i.total_amount::text AS total,
       a.ordered_quantity::text AS ordered,a.accepted_quantity::text AS accepted,
       a.billed_quantity::text AS billed,a.quantity_variance::text AS quantity_variance,
       a.max_unit_price_variance::text AS price_variance,a.amount_variance::text AS amount_variance
FROM purchasing.v_three_way_match_audit a JOIN purchasing.supplier_invoice i USING(invoice_id)
WHERE a.receipt_no IN ('GR-INV-UI-101','GR-INV-UI-102')
ORDER BY a.invoice_id DESC LIMIT 20
"""


class SupplierInvoiceHandler(Handler):
    def local(self):
        return self.headers.get("Host") in {f"localhost:{self.server.server_port}", f"127.0.0.1:{self.server.server_port}"}

    def reply(self, code, obj):
        return self.respond(code, json.dumps(obj, ensure_ascii=False).encode(), "application/json; charset=utf-8")

    def do_GET(self):
        if not self.local():
            return self.reply(403, {"result": "forbidden"})
        path = urlsplit(self.path).path
        if path == "/supplier-invoice":
            return self.serve_page("supplier-invoice")
        if path != "/api/supplier-invoice":
            return super().do_GET()
        try:
            return self.reply(200, {"receipts": read_view(RECEIPTS), "history": read_view(HISTORY)})
        except (subprocess.SubprocessError, OSError, ValueError):
            return self.reply(503, {"result": "unavailable"})

    def do_POST(self):
        host = self.headers.get("Host")
        if (not self.local() or os.environ.get("ERP_DATABASE") not in DEMO_DBS
                or self.headers.get("Origin") != f"http://{host}"
                or self.headers.get("X-ERP-Demo") != "1"
                or self.headers.get_content_type() != "application/json"
                or self.headers.get("Transfer-Encoding") is not None):
            return self.reply(403, {"result": "forbidden"})
        if self.path != "/api/supplier-invoice":
            return self.reply(404, {"result": "not_found"})
        try:
            length = int(self.headers.get("Content-Length", "0"))
            if not 1 <= length <= 2048:
                raise ValueError
            dto = json.loads(self.rfile.read(length))
            fields = {"receipt_line_id", "invoice_no", "issued_on", "due_on", "quantity", "unit_price", "tax_rate"}
            if not isinstance(dto, dict) or dto.keys() != fields:
                raise ValueError
            if type(dto["receipt_line_id"]) is not int or not 0 < dto["receipt_line_id"] < 2**31:
                raise ValueError
            if not isinstance(dto["invoice_no"], str) or not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9 /_.-]{0,49}", dto["invoice_no"]):
                raise ValueError
            for key, integer_digits, fraction_digits in (("quantity", 9, 3), ("unit_price", 10, 2), ("tax_rate", 3, 2)):
                value = dto[key]
                if not isinstance(value, str) or not re.fullmatch(
                    rf"[0-9]{{1,{integer_digits}}}(?:\.[0-9]{{1,{fraction_digits}}})?", value
                ):
                    raise ValueError
            for key in ("issued_on", "due_on"):
                if not isinstance(dto[key], str) or date.fromisoformat(dto[key]).isoformat() != dto[key]:
                    raise ValueError
        except (ValueError, TypeError):
            return self.reply(400, {"result": "invalid_input"})
        args = [part for key, value in dto.items() for part in ("-v", f"{key}={value}")]
        env = dict(os.environ, PGOPTIONS="-c default_transaction_read_only=off -c statement_timeout=3500", PGCONNECT_TIMEOUT="3")
        try:
            result = subprocess.run(
                [os.environ.get("ERP_PSQL", "psql"), "-X", "-w", "-qAt", "-v", "ON_ERROR_STOP=1",
                 "-v", "VERBOSITY=verbose", *args, "-d", os.environ["ERP_DATABASE"], "-f", str(ROOT / "supplier-invoice-action.sql")],
                env=env, capture_output=True, text=True, check=True, timeout=5,
            )
            return self.reply(201, {"result": "recorded", "invoice": json.loads(result.stdout)})
        except subprocess.CalledProcessError as exc:
            if "23505:" in exc.stderr:
                return self.reply(409, {"result": "duplicate_invoice"})
            if "supplier_invoice_overbilling" in exc.stderr:
                return self.reply(409, {"result": "overbilling"})
            if "no rows returned for" in exc.stderr:
                return self.reply(404, {"result": "receipt_not_available"})
            if "22023:" in exc.stderr or "22008:" in exc.stderr:
                return self.reply(400, {"result": "invalid_input"})
            return self.reply(503, {"result": "unavailable"})
        except (subprocess.SubprocessError, OSError, ValueError):
            return self.reply(503, {"result": "unavailable"})


if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("--port", type=int, required=True)
    args = p.parse_args()
    if os.environ.get("ERP_DATABASE") not in DEMO_DBS:
        p.error("Choose an isolated ERP demo database")
    ThreadingHTTPServer(("127.0.0.1", args.port), SupplierInvoiceHandler).serve_forever()
