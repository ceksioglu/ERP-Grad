"""Local HTTP regression for approval, part payment, retries and full settlement."""
from concurrent.futures import ThreadPoolExecutor
import json
import os
import subprocess
from urllib.error import HTTPError
from urllib.parse import urlsplit
from urllib.request import ProxyHandler, Request, build_opener
from uuid import uuid4

DB="erp_grad_pr6_integrated_verify"
assert os.environ.get("ERP_DATABASE")==DB and "/erp6ui." in os.environ.get("PGHOST","")
u=urlsplit(os.environ["ERP_PREVIEW_SUPPLIER_INVOICE"])
assert u.hostname=="127.0.0.1"
origin=f"http://{u.netloc}"
opener=build_opener(ProxyHandler({}))


def request(route="", dto=None):
    data=None if dto is None else json.dumps(dto).encode()
    req=Request(origin+"/api/supplier-invoice"+route,data=data,
                headers={"Origin":origin,"X-ERP-Demo":"1","Content-Type":"application/json"})
    try:
        response=opener.open(req,timeout=8)
    except HTTPError as error:
        response=error
    with response:
        return response.status,json.load(response)


def db(query):
    return json.loads(subprocess.check_output(["psql","-X","-w","-qAt","-v","ON_ERROR_STOP=1","-d",DB,"-c",query],timeout=5))


assert db("SELECT to_json(inet_server_addr() IS NULL)") is True
status,model=request()
assert status==200
receipt=next(r for r in model["receipts"] if r["receipt_no"]=="GR-INV-UI-102")
status,record=request(dto={"receipt_line_id":receipt["receipt_line_id"],"invoice_no":"APP-PAY-HTTP-01",
                          "issued_on":"2026-12-03","due_on":"2027-01-02","quantity":"1","unit_price":"105","tax_rate":"20"})
assert status==201 and record["invoice"]["total"]=="126.00",(status,record)
inv=record["invoice"]["invoice_id"]
assert type(inv) is int
initial_moves=db("SELECT count(*) FROM inventory.stock_movement")
first={"invoice_id":inv,"request_id":str(uuid4()),"amount":"40.00","paid_on":"2026-12-06"}
assert request("/pay",first)==(409,{"result":"invoice_not_approved"})
assert request("/approve",{"invoice_id":inv,"acknowledge":False})==(409,{"result":"price_difference_needs_review"})
assert request("/approve",{"invoice_id":inv,"acknowledge":True})==(200,{"result":"approved"})
assert request("/approve",{"invoice_id":inv,"acknowledge":True})==(200,{"result":"already_approved"})
assert request("/pay",dict(first,paid_on="2026-12-01"))==(409,{"result":"payment_before_invoice"})
assert request("/pay",dict(first,amount="126.01"))==(409,{"result":"payment_exceeds_balance"})
status,part=request("/pay",first)
assert status==200 and part["result"]=="paid" and part["balance_due"]==86,part
status,retry=request("/pay",first)
assert status==200 and retry==dict(part,result="already_paid"),retry
assert request("/pay",dict(first,amount="41.00"))==(409,{"result":"payment_request_conflict"})
with ThreadPoolExecutor(max_workers=2) as pool:
    race=list(pool.map(lambda token: request("/pay",dict(first,request_id=str(token),amount="86.00")),[uuid4(),uuid4()]))
assert sorted((code,row["result"]) for code,row in race)==[(200,"paid"),(409,"payment_exceeds_balance")],race
observed=db(f"""SELECT json_build_object(
'status',i.status,'approved',i.approved_by IS NOT NULL,'paid',i.paid_amount,'currency',i.currency_code,
'allocations',(SELECT count(*) FROM purchasing.supplier_payment_allocation a WHERE a.invoice_id=i.invoice_id),
'amounts',(SELECT array_agg(a.amount ORDER BY a.amount) FROM purchasing.supplier_payment_allocation a WHERE a.invoice_id=i.invoice_id)
) FROM purchasing.supplier_invoice i WHERE i.invoice_id={inv}""")
assert observed==dict(status="APPROVED",approved=True,paid=126,currency="TRY",allocations=2,amounts=[40,86]),observed
assert db("SELECT count(*) FROM inventory.stock_movement")==initial_moves
print("PASS: approval is required, price variance acknowledged, 40 + 86 settles 126 once, replay and overpayment rejected, no stock movement")
