from concurrent.futures import ThreadPoolExecutor
from datetime import date,timedelta
from urllib.request import Request,urlopen
from urllib.error import HTTPError
import json, time
base='http://127.0.0.1:48780'
def req(path, payload=None, origin=base):
    headers={'Content-Type':'application/json','X-ERP-Demo':'1','Origin':origin}
    r=Request(base+path, None if payload is None else json.dumps(payload).encode(),headers)
    try:
        with urlopen(r,timeout=8) as f:
            return f.status, f.read()
    except HTTPError as err:
        return err.code, err.read()
def model():
    c,b=req('/api/h2r')
    assert c==200,(c,b)
    return json.loads(b)
assert b'Assignments' in req('/h2r')[1]
assert 'Atama ve geçmiş'.encode() in req('/h2r?lang=tr')[1]
m=model()
assert m['history']==[],m['history']
e=m['employees'][0]; d1,d2=m['departments'][:2]; p1,p2=m['positions'][:2]; a1,a2=m['managers'][:2]
today=date.fromisoformat(m['today'])
first=(today-timedelta(days=20)).isoformat()
transfer=(today-timedelta(days=10)).isoformat()
def make(d,p,a,day):
    return {'employee':e['id'],'department':d['id'],'position':p['id'],'manager':a['id'],'date':day}
def post(body,origin=base):
    c,b=req('/api/h2r/assign', body, origin)
    return c,json.loads(b)
first_args=make(d1,p1,a1,first)
new_args=make(d2,p2,a2,transfer)
assert post(dict(first_args, date=(today-timedelta(days=45)).isoformat(),manager=a2['id']))==(409,{'error':'manager_date'})
assert post(dict(first_args, date=(today+timedelta(days=1)).isoformat()))==(409,{'error':'employee_date'})
assert post(dict(first_args, position=2147483647))==(409,{'error':'invalid_selection'})
assert post(first_args,'http://127.0.0.1:49000')==(403,{'error':'local_only'})
assert model()['history']==[]
assert post(first_args)==(200,{'result':'assigned'})
def item(d,p,a,day,end):
    return {'employee':e['id'],'department':d['label'],'position':p['label'],'manager':a['label'],'start':day,'end':end}
assert model()['history']==[item(d1,p1,a1,first,None)]
with ThreadPoolExecutor(2) as pool:
    results=list(pool.map(post,[new_args,new_args]))
assert sorted(results)==[(200,{'result':'assigned'}),(409,{'error':'date_order'})],results
assert model()['history']==[item(d2,p2,a2,transfer,None),item(d1,p1,a1,first,(date.fromisoformat(transfer)-timedelta(days=1)).isoformat())]
assert post(dict(new_args,date='2026-02-30'))==(400,{'error':'invalid_request'})
assert post(dict(new_args,date=first))==(409,{'error':'date_order'})
with urlopen('http://127.0.0.1:48779/api/h2r',timeout=5) as f:
    assert json.load(f)['history']==[]
print('PASS: EN/TR, first assignment, 2-way concurrent transfer, old department/role/manager preserved, exact last day, invalid date/position/manager and cross-origin blocked, separate preview clean.')
