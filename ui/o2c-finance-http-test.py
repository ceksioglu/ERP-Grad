"""Run against the isolated integrated or standalone O2C verification server."""
import json
import os
import re
import subprocess
from concurrent.futures import ThreadPoolExecutor
from select import select
from time import monotonic, sleep
from urllib.error import HTTPError
from urllib.request import ProxyHandler, Request, build_opener
from uuid import uuid4

DB = os.environ["ERP_DATABASE"]
BASE = os.environ["ERP_PREVIEW_O2C"].removesuffix("/o2c")
if (DB not in {"erp_grad_pr6_o2c_verify","erp_grad_pr6_integrated_verify"}
    or not os.environ.get("PGHOST","").startswith(("/tmp/","/private/tmp/"))
    or not re.fullmatch(r"http://127\.0\.0\.1:\d+",BASE)):
    raise SystemExit("Use the isolated O2C verification demo")

HEADERS = {"Content-Type":"application/json","X-ERP-Demo":"1","Origin":BASE}


def request(path,payload=None,expected=200,origin=BASE):
    try:
        response=build_opener(ProxyHandler({})).open(Request(BASE+path,
            None if payload is None else json.dumps(payload).encode(),dict(HEADERS,Origin=origin)),timeout=7)
    except HTTPError as error:
        response=error
    with response:
        body=json.load(response)
        if expected is None:
            return response.status,body
        assert response.status==expected,(response.status,body)
    return body


def sql(query):
    return subprocess.check_output(
        ["psql","-XqAt","-w","-v","ON_ERROR_STOP=1","-d",DB,"-c",query],text=True,timeout=6
    ).strip()


def snapshot():
    return json.loads(sql(f"""
        SELECT json_build_object('qtys', (SELECT json_build_array(shipped_quantity,invoiced_quantity,returned_quantity)
              FROM sales.sales_order_line WHERE order_line_id={line}),
             'balance', (SELECT quantity_on_hand FROM inventory.stock_balance WHERE location_id={warehouse} AND item_id={item}),
             'invoices',(SELECT count(*) FROM demo_o2c.finance_invoices),
             'amounts', (SELECT coalesce(json_agg(json_build_array(i.total_amount,i.paid_amount,i.credited_amount,
                                  i.refunded_amount) ORDER BY i.invoice_id),'[]'::json)
                         FROM sales.customer_invoice i JOIN demo_o2c.finance_invoices USING(invoice_id)),
             'payments',(SELECT count(*) FROM sales.customer_payment p JOIN demo_o2c.finance_invoices USING(invoice_id)),
             'returns',(SELECT count(*) FROM sales.sales_return WHERE order_line_id={line}),
             'credits',(SELECT count(*) FROM sales.credit_note c JOIN demo_o2c.finance_invoices USING(invoice_id)),
             'return_movements',(SELECT count(*) FROM inventory.stock_movement
                                  WHERE location_id={warehouse} AND item_id={item} AND movement_type='SALE_RETURN'),
             'requests',(SELECT count(*) FROM demo_o2c.finance_requests))
    """))


def payload(action,amount,invoice=0,warehouse=0):
    return {"token":str(uuid4()),"action":action,"line":line,"invoice":invoice,"warehouse":warehouse,"amount":amount}


def op(data,expected=200):
    return request("/api/o2c-finance",data,expected)


def unchanged(data,reason):
    before=snapshot()
    assert op(data,409)=={"result":reason}
    assert snapshot()==before


def verify_replay(data,result):
    before=snapshot()
    assert op(data)==dict(result,replayed=True)
    assert snapshot()==before


def overlapping_payments(invoice_id):
    attempts=[payload("payment","240",invoice_id) for _ in range(2)]
    assert attempts[0]["token"]!=attempts[1]["token"]
    before=snapshot()

    # Hold the order row until both HTTP transactions are waiting, not merely submitted.
    gate=subprocess.Popen(["psql","-XqAt","-w","-v","ON_ERROR_STOP=1","-d",DB],
                          stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True)
    try:
        gate.stdin.write(f"BEGIN; SELECT so.order_id FROM sales.sales_order so "
                         f"JOIN sales.sales_order_line l USING(order_id) "
                         f"WHERE l.order_line_id={line} FOR UPDATE OF so;\n")
        gate.stdin.flush()
        assert select([gate.stdout],[],[],3)[0] and gate.stdout.readline().strip().isdigit(), "Could not lock fixture order"
        with ThreadPoolExecutor(max_workers=2) as pool:
            try:
                requests=[pool.submit(op,data,None) for data in attempts]
                deadline=monotonic()+2.5
                while True:
                    waiting=sql("""
                        SELECT count(*) FROM pg_stat_activity
                        WHERE datname=current_database() AND wait_event_type='Lock'
                          AND query LIKE '%FOR UPDATE OF so,l%'
                    """)
                    if waiting=="2":
                        break
                    assert monotonic()<deadline, f"Expected two overlapping payment transactions, observed {waiting}"
                    sleep(0.02)
            finally:
                # Ending this test-only session releases its row lock, including on assertion failure.
                gate.stdin.close()
                gate.wait(timeout=3)
            replies=[future.result() for future in requests]
    finally:
        if gate.poll() is None:
            gate.kill()
            gate.wait()
        if not gate.stdin.closed:
            gate.stdin.close()
        gate.stdout.close()

    assert sorted((status,result["result"]) for status,result in replies)==[
        (200,"paid"),(409,"outside_balance")
    ],replies
    winner=next((data,result) for data,(status,result) in zip(attempts,replies) if status==200)
    loser=next((data,result) for data,(status,result) in zip(attempts,replies) if status==409)
    assert loser[1]=={"result":"outside_balance"},loser
    assert snapshot()==dict(before,amounts=[[240,240,0,0]],payments=before["payments"]+1,
                            requests=before["requests"]+1)
    model=request("/api/o2c-finance")
    details=next(i for i in model["invoices"] if i["invoice_id"]==invoice_id)
    assert details["balance"]==0,details
    print("PASS: PostgreSQL observed two overlapping requests; one TRY 240 payment recorded, one rejected, zero due.")
    return winner


assert sql("SELECT CASE WHEN inet_server_addr() IS NULL THEN current_database() END")==DB
shipment=request("/api/o2c")
fixture=next(l for l in shipment["lines"] if l["order_no"]=="O2C-FIN-101")
line,item=fixture["order_line_id"],fixture["item_id"]
warehouse=int(sql("SELECT location_id FROM inventory.stock_location WHERE location_code='O2C-UI-A'"))
assert snapshot()=={"qtys":[0,0,0],"balance":5,"invoices":0,"amounts":[],"payments":0,"returns":0,"credits":0,"return_movements":0,"requests":0}
assert request("/api/o2c-finance",payload("invoice","2"),403,origin="http://127.0.0.1:1")=={"result":"forbidden"}
unchanged(payload("invoice","2"),"not_invoiceable")
unchanged(payload("invoice","1")|{"line":2147483647},"invalid_selection")
serial_line=next(l["order_line_id"] for l in shipment["lines"] if l["order_no"]=="O2C-UI-101")
unchanged(payload("invoice","1")|{"line":serial_line},"invalid_selection")
ship=request("/api/o2c/ship",{"token":str(uuid4()),"line":line,"warehouse":warehouse,"quantity":"2"})
assert ship["result"]=="shipped",ship
unchanged(payload("invoice","3"),"not_invoiceable")

args=payload("invoice","2")
invoice=op(args)
assert invoice["result"]=="invoiced" and invoice["reference"].startswith("DINV-"),invoice
verify_replay(args,invoice)
unchanged(dict(args,amount="1"),"token_conflict")
iid=invoice["invoice_id"]
unchanged(payload("invoice","1"),"not_invoiceable")
unchanged(payload("payment","1",2147483647),"invoice_not_available")
unchanged(payload("payment","240.01",iid),"outside_balance")
unchanged(payload("refund","1",iid),"outside_balance")

args,paid=overlapping_payments(iid)
assert paid["result"]=="paid" and paid["reference"].startswith("DPAY-"),paid
verify_replay(args,paid)
unchanged(payload("payment","1",iid),"outside_balance")
unchanged(payload("return","3",iid,warehouse),"not_returnable")
unchanged(payload("return","1",iid,2147483647),"not_returnable")
unchanged(payload("return","0.5",iid,warehouse),"not_returnable")
args=payload("return","1",iid,warehouse)
returned=op(args)
assert returned["result"]=="returned" and returned["reference"].startswith("DCN-"),returned
verify_replay(args,returned)
unchanged(payload("payment","1",iid),"outside_balance")
unchanged(payload("refund","120.01",iid),"outside_balance")
assert next(i["balance"] for i in request("/api/o2c-finance")["invoices"] if i["invoice_id"]==iid)==-120

args=payload("refund","120",iid)
refunded=op(args)
assert refunded["result"]=="refunded" and refunded["reference"].startswith("DREF-"),refunded
verify_replay(args,refunded)
unchanged(payload("refund","1",iid),"outside_balance")
assert snapshot()=={"qtys":[2,2,1],"balance":4,"invoices":1,"amounts":[[240,240,120,120]],"payments":2,"returns":1,"credits":1,"return_movements":1,"requests":4}
model=request("/api/o2c-finance")
details=next(i for i in model["invoices"] if i["invoice_id"]==iid)
for key,value in {"total_amount":240,"paid_amount":240,"credited_amount":120,"refunded_amount":120,"balance":0,"returnable":1}.items():
    assert details[key]==value,details
print("PASS: shipped 2, invoice TRY 240, paid TRY 240, return 1 with TRY 120 credit and one stock movement, refund TRY 120, zero balance; replay and invalid cases made no writes.")
