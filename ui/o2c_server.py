"""Loopback-only O2C demonstration; no writes outside its named synthetic database."""
import argparse
from http.server import ThreadingHTTPServer
import json
import os
import re
import subprocess
from uuid import UUID, uuid4
from urllib.parse import urlsplit
from server import Handler, ROOT, read_view

DBS = {"erp_grad_pr6_o2c_demo", "erp_grad_pr6_o2c_verify", 'erp_grad_pr6_integrated_demo', 'erp_grad_pr6_integrated_verify'}
DEMO_RUN_ID = uuid4().hex
MODEL = """
SELECT coalesce((SELECT json_agg(l ORDER BY order_no,line_no) FROM demo_o2c.order_lines l),'[]') AS lines,
       coalesce((SELECT json_agg(s ORDER BY location_id,item_id) FROM demo_o2c.stock s),'[]') AS stock,
       coalesce((SELECT json_agg(x ORDER BY movement_id DESC) FROM (
         SELECT m.movement_id,'O2CUI-'||m.movement_id AS movement_no,r.line_id AS order_line_id,w.location_name,m.quantity,m.moved_on
         FROM demo_o2c.requests r JOIN inventory.stock_movement m USING(movement_id)
         JOIN inventory.stock_location w ON w.location_id=m.location_id
       ) x),'[]') AS shipments
"""

FINANCE_MODEL = """
SELECT coalesce((SELECT json_agg(x ORDER BY order_no,line_no) FROM (
    SELECT l.order_line_id,l.order_no,l.line_no,l.item_name,m.shipped_quantity-m.invoiced_quantity AS invoiceable
    FROM demo_o2c.order_lines l JOIN sales.sales_order_line m USING(order_line_id)
    JOIN core.item i ON i.item_id=m.item_id WHERE NOT i.is_serialized
)x),'[]') AS lines,
coalesce((SELECT json_agg(x ORDER BY invoice_id DESC) FROM (
    SELECT i.invoice_id,i.invoice_no,f.order_line_id,l.order_no,l.line_no,i.total_amount,i.paid_amount,
           i.credited_amount,i.refunded_amount,i.total_amount-i.credited_amount-i.paid_amount+i.refunded_amount AS balance,
           li.quantity-coalesce((SELECT sum(r.quantity) FROM sales.sales_return r JOIN sales.credit_note c USING(credit_note_id)
                                WHERE c.invoice_id=i.invoice_id),0) AS returnable
    FROM demo_o2c.finance_invoices f JOIN sales.customer_invoice i USING(invoice_id)
    JOIN sales.customer_invoice_line li USING(invoice_id) JOIN demo_o2c.order_lines l ON l.order_line_id=f.order_line_id
    WHERE i.status='ISSUED'
)x),'[]') AS invoices,
coalesce((SELECT json_agg(x ORDER BY location_id) FROM (
    SELECT location_id,location_name FROM demo_o2c.warehouses JOIN inventory.stock_location USING(location_id)
)x),'[]') AS warehouses,
coalesce((SELECT json_agg(x ORDER BY payment_id DESC) FROM (
    SELECT p.payment_id,p.payment_no,p.invoice_id,p.payment_type,p.amount,p.paid_on
    FROM sales.customer_payment p JOIN demo_o2c.finance_invoices USING(invoice_id)
)x),'[]') AS payments,
coalesce((SELECT json_agg(x ORDER BY return_id DESC) FROM (
    SELECT r.return_id,c.credit_note_no,c.invoice_id,r.quantity,c.subtotal_amount+c.tax_amount AS credit_amount
    FROM sales.sales_return r JOIN sales.credit_note c USING(credit_note_id) JOIN demo_o2c.finance_invoices i USING(invoice_id)
)x),'[]') AS returns
"""

class ShipmentHandler(Handler):
    def local(self):
        return self.headers.get("Host") in {f"127.0.0.1:{self.server.server_port}", f"localhost:{self.server.server_port}"}

    def reply(self, code, payload):
        return self.respond(code, json.dumps(payload, ensure_ascii=False).encode(), "application/json; charset=utf-8")

    def do_GET(self):
        path = urlsplit(self.path).path
        if not self.local():
            return self.reply(403, {"result":"forbidden"})
        if path == "/o2c":
            return self.serve_page("o2c")
        if path == "/o2c-finance":
            return self.respond(200, (ROOT / "o2c-finance.html").read_bytes(), "text/html; charset=utf-8")
        if path == "/api/o2c-finance":
            try:
                return self.reply(200, read_view(FINANCE_MODEL)[0])
            except (subprocess.SubprocessError,OSError,ValueError,IndexError):
                return self.reply(503, {"result":"unavailable"})
        if path == "/api/o2c":
            try:
                return self.reply(200, dict(read_view(MODEL)[0], demo_run=DEMO_RUN_ID))
            except (subprocess.SubprocessError,OSError,ValueError,IndexError):
                return self.reply(503, {"result":"unavailable"})
        return super().do_GET()

    def do_POST(self):
        db=os.environ.get("ERP_DATABASE")
        if (db not in DBS or not self.local() or self.headers.get("Origin") != "http://" + self.headers.get("Host","")
            or self.headers.get("X-ERP-Demo") != "1" or self.headers.get_content_type() != "application/json"
            or self.headers.get("Transfer-Encoding") is not None):
            return self.reply(403, {"result":"forbidden"})
        if self.path == "/api/o2c-finance":
            return self.finance(db)
        if self.path != "/api/o2c/ship":
            return self.reply(404, {"result":"invalid_selection"})
        if self.headers.get("X-ERP-Demo-Run", DEMO_RUN_ID) != DEMO_RUN_ID:
            return self.reply(409, {"result":"stale_demo"})
        try:
            n=int(self.headers.get("Content-Length","0"))
            if not 1<=n<=1024: raise ValueError()
            data=json.loads(self.rfile.read(n))
            if not isinstance(data,dict) or data.keys()!={"token","line","warehouse","quantity"}: raise ValueError()
            token=UUID(data["token"])
            line,warehouse,q=data["line"],data["warehouse"],data["quantity"]
            if any(type(x) is not int or not 0<x<2**31 for x in (line,warehouse)): raise ValueError()
            if not isinstance(q,str) or not re.fullmatch(r"[0-9]{1,9}(?:\.[0-9]{1,3})?",q): raise ValueError()
        except (TypeError,ValueError,AttributeError,UnicodeError):
            return self.reply(400, {"result":"invalid_input"})
        env=dict(os.environ,PGOPTIONS="-c default_transaction_read_only=off -c statement_timeout=3500",PGCONNECT_TIMEOUT="3")
        try:
            r=subprocess.run([os.environ.get("ERP_PSQL","psql"),"-X","-w","-qAt","-v","ON_ERROR_STOP=1","-v","VERBOSITY=verbose","-v",f"request_token={token}","-v",f"line_key={line}","-v",f"warehouse_key={warehouse}","-v",f"quantity={q}","-d",db,"-f",str(ROOT / "o2c-ship.sql")],
                             env=env,capture_output=True,text=True,check=True,timeout=5)
            payload=json.loads(r.stdout)
            return self.reply(200 if payload["result"] in ("shipped","already_shipped") else 409,payload)
        except subprocess.CalledProcessError as exc:
            if '23514' in exc.stderr and 'stock_not_negative' in exc.stderr:
                return self.reply(409, {"result":"low_stock"})
            return self.reply(503, {"result":"unavailable"})
        except (subprocess.SubprocessError,OSError,ValueError,KeyError):
            return self.reply(503, {"result":"unavailable"})

    def finance(self, db):
        try:
            n=int(self.headers.get("Content-Length","0"))
            if not 1<=n<=1024:
                raise ValueError()
            data=json.loads(self.rfile.read(n))
            if not isinstance(data,dict) or data.keys()!={"token","action","line","invoice","warehouse","amount"}:
                raise ValueError()
            token=UUID(data["token"])
            action,line,invoice,warehouse,amount=(data[k] for k in ("action","line","invoice","warehouse","amount"))
            if action not in ("invoice","payment","return","refund"):
                raise ValueError()
            if any(type(x) is not int or not 0<=x<2**31 for x in (line,invoice,warehouse)) or line==0:
                raise ValueError()
            if (invoice==0)!=(action=="invoice") or (warehouse>0)!=(action=="return"):
                raise ValueError()
            digits=2 if action in ("payment","refund") else 3
            if not isinstance(amount,str) or not re.fullmatch(r"[0-9]{1,9}(?:\.[0-9]{1,"+str(digits)+r"})?",amount):
                raise ValueError()
        except (TypeError,ValueError,AttributeError,UnicodeError):
            return self.reply(400,{"result":"invalid_input"})
        arguments=[]
        for name,value in (("token",token),("action",action),("line",line),("invoice",invoice),
                           ("warehouse",warehouse),("amount",amount)):
            arguments+=["-v",f"{name}={value}"]
        env=dict(os.environ,PGOPTIONS="-c default_transaction_read_only=off -c statement_timeout=3500",PGCONNECT_TIMEOUT="3")
        try:
            run=subprocess.run([os.environ.get("ERP_PSQL","psql"),"-X","-w","-qAt","-v","ON_ERROR_STOP=1",
                                *arguments,"-d",db,"-f",str(ROOT / "o2c-finance-action.sql")],
                                env=env,capture_output=True,text=True,check=True,timeout=5)
            output=json.loads(run.stdout)
            return self.reply(200 if output["result"] in {"invoiced","paid","returned","refunded"} else 409,output)
        except (subprocess.SubprocessError,OSError,ValueError,KeyError):
            return self.reply(503,{"result":"unavailable"})

if __name__ == "__main__":
    p=argparse.ArgumentParser()
    p.add_argument("--port",type=int,default=48771)
    args=p.parse_args()
    if os.environ.get("ERP_DATABASE") not in DBS:
        p.error("Choose a dedicated O2C demo database")
    ThreadingHTTPServer(("127.0.0.1",args.port),ShipmentHandler).serve_forever()
