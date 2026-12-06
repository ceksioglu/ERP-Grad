"""Supplier invoice approval and simulated settlement in the isolated local demo."""
import argparse
import hashlib
import json
import os
import re
import subprocess
from datetime import date
from http.server import ThreadingHTTPServer
from urllib.parse import urlsplit
from uuid import UUID

from server import Handler, ROOT, read_view

DEMO_DBS = {"erp_grad_pr6_integrated_demo", "erp_grad_pr6_integrated_verify"}
# The isolated runner creates a new socket directory for every database.
DEMO_INSTANCE = hashlib.sha256(
    (os.getenv("PGHOST", "") + ":" + os.getenv("PGPORT", "") + ":" + os.getenv("ERP_DATABASE", "")).encode()
).hexdigest()
RECEIPTS = """
SELECT r.receipt_line_id, g.receipt_no, o.order_no, s.supplier_name, o.currency_code,
       i.item_code, r.accepted_quantity::text AS accepted,
       (r.accepted_quantity-r.billed_quantity)::text AS available, l.unit_price::text AS order_price
FROM purchasing.goods_receipt_line r JOIN purchasing.goods_receipt g USING(receipt_id)
JOIN purchasing.purchase_order o ON o.order_id=r.order_id
JOIN purchasing.purchase_order_line l ON l.order_line_id=r.order_line_id
JOIN core.supplier s ON s.supplier_id=o.supplier_id JOIN core.item i ON i.item_id=r.item_id
WHERE r.movement_id IS NOT NULL AND r.accepted_quantity>r.billed_quantity
ORDER BY g.receipt_no, r.line_no
"""
# Select invoices first; limit by invoice count, not by receipt-line count.
HISTORY = """
WITH recent AS (
    SELECT * FROM purchasing.supplier_invoice ORDER BY invoice_id DESC LIMIT 20
)
SELECT i.invoice_id,i.invoice_no,i.status,o.order_no,i.currency_code AS currency,
       i.subtotal_amount::text AS subtotal,i.tax_amount::text AS tax,i.total_amount::text AS total,
       i.paid_amount::text AS paid,
       (i.total_amount-i.credited_amount-i.paid_amount+i.refunded_amount)::text AS balance_due,
       COALESCE(m.has_price_variance,false) AS has_price_variance,
       COALESCE(m.lines,'[]'::json) AS match_lines
FROM recent i JOIN purchasing.purchase_order o USING(order_id)
LEFT JOIN LATERAL (
    SELECT bool_or(a.has_price_variance) AS has_price_variance,
           json_agg(row_to_json(a) ORDER BY a.receipt_line_id) AS lines
    FROM (
        SELECT m.receipt_no,m.receipt_line_id,it.item_code,
               m.ordered_quantity::text AS ordered,m.accepted_quantity::text AS accepted,
               m.billed_quantity::text AS billed,m.quantity_variance::text AS quantity_variance,
               m.max_unit_price_variance::text AS price_variance,m.amount_variance::text AS amount_variance,
               m.has_price_variance
        FROM purchasing.v_three_way_match_audit m JOIN core.item it USING(item_id)
        WHERE m.invoice_id=i.invoice_id
    ) a
) m ON true
ORDER BY i.invoice_id DESC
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
            return self.reply(200, {"receipts": read_view(RECEIPTS), "history": read_view(HISTORY), "demo_instance": DEMO_INSTANCE})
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
        if self.path in {"/api/supplier-invoice/approve","/api/supplier-invoice/pay"}:
            instance = self.headers.get("X-ERP-Demo-Instance")
            if instance is not None and instance != DEMO_INSTANCE:
                return self.reply(409, {"result": "demo_changed"})
            return self.approval_or_payment(self.path.endswith("/approve"))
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

    def approval_or_payment(self, approve):
        try:
            length = int(self.headers.get("Content-Length", "0"))
            if not 1 <= length <= 1024:
                raise ValueError
            dto = json.loads(self.rfile.read(length))
            keys = {"invoice_id", "acknowledge"} if approve else {"invoice_id", "request_id", "amount", "paid_on"}
            if not isinstance(dto, dict) or dto.keys() != keys:
                raise ValueError
            if type(dto["invoice_id"]) is not int or not 0 < dto["invoice_id"] < 2**31:
                raise ValueError
            if approve:
                if type(dto["acknowledge"]) is not bool:
                    raise ValueError
            else:
                canonical = str(UUID(dto["request_id"]))
                if not isinstance(dto["amount"], str) or not re.fullmatch(r"[0-9]{1,20}(\.[0-9]{1,2})?", dto["amount"]):
                    raise ValueError
                if not isinstance(dto["paid_on"], str) or date.fromisoformat(dto["paid_on"]).isoformat() != dto["paid_on"]:
                    raise ValueError
                dto["request_id"] = canonical
        except (ValueError, TypeError, AttributeError):
            return self.reply(400, {"result": "invalid_input"})
        if approve:
            dto["acknowledge"] = "true" if dto["acknowledge"] else "false"
        args = [part for key,value in dto.items() for part in ("-v", f"{key}={value}")]
        env = dict(os.environ, PGOPTIONS="-c default_transaction_read_only=off -c statement_timeout=3500", PGCONNECT_TIMEOUT="3")
        try:
            proc = subprocess.run(
                [os.getenv("ERP_PSQL","psql"), "-X", "-w", "-qAt", "-v", "ON_ERROR_STOP=1",
                 "-v", f"approve={'true' if approve else 'false'}", *args,
                 "-d", os.environ["ERP_DATABASE"], "-f", str(ROOT / "supplier-payment-action.sql")],
                env=env,capture_output=True,text=True,check=True,timeout=5,
            )
            return self.reply(200,json.loads(proc.stdout))
        except subprocess.CalledProcessError as err:
            known = {"invoice_not_found":404, "invalid_payment":400,
                     "price_difference_needs_review":409, "invoice_totals_do_not_match":409,
                     "invoice_cannot_be_approved":409, "invoice_not_approved":409, "payment_exceeds_balance":409,
                     "payment_before_invoice":409, "payment_request_conflict":409}
            for code,status in known.items():
                if code in err.stderr:
                    return self.reply(status,{"result":code})
            return self.reply(503,{"result":"unavailable"})
        except (subprocess.SubprocessError, OSError, ValueError):
            return self.reply(503,{"result":"unavailable"})


if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("--port", type=int, required=True)
    args = p.parse_args()
    if os.environ.get("ERP_DATABASE") not in DEMO_DBS:
        p.error("Choose an isolated ERP demo database")
    ThreadingHTTPServer(("127.0.0.1", args.port), SupplierInvoiceHandler).serve_forever()
