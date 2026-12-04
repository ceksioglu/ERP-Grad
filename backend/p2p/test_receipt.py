"""Integration tests. Requires an isolated seeded erp_core_p2p_verify database."""
from concurrent.futures import ThreadPoolExecutor
import json
from pathlib import Path
import subprocess

DB = 'erp_core_p2p_verify'
SCRIPT = Path(__file__).with_name('post_receipt.sql')

def psql(*args):
    return subprocess.run(
        ['psql', '-X', '-qAt', '-v', 'ON_ERROR_STOP=1', '-d', DB, *args],
        check=True, text=True, capture_output=True,
    ).stdout.strip()

def query(sql):
    return psql('-c', sql)

fixture = query("""
WITH test_order AS (
 INSERT INTO purchasing.purchase_order
  (order_no,supplier_id,ordered_on,expected_on,payment_terms_days,currency_code,status,created_by)
 SELECT 'PORT-P2P-VERIFY',supplier_id,CURRENT_DATE-1,CURRENT_DATE+7,30,'TRY','DRAFT',
        (SELECT employee_id FROM core.employee WHERE employee_no='E-0004')
 FROM core.supplier WHERE supplier_code='T-0002'
 RETURNING order_id,created_by
), test_line AS (
 INSERT INTO purchasing.purchase_order_line(order_id,line_no,item_id,quantity,unit_price)
 SELECT order_id,1,item_id,10,1 FROM test_order CROSS JOIN core.item WHERE item_code='HM-0002'
 RETURNING order_line_id
)
SELECT json_build_object('order_id',order_id,'order_line_id',order_line_id,
  'location_id',(SELECT location_id FROM inventory.stock_location WHERE location_code='DEPO-ANA'),
  'received_by',created_by,'received_on',CURRENT_DATE)
FROM test_order CROSS JOIN test_line;
""")
defaults = json.loads(fixture)
order = defaults['order_id']
line = defaults['order_line_id']
loc = defaults['location_id']
actor = defaults['received_by']

def call(**changes):
    data = dict(defaults, accepted_quantity=2, receipt_no='PORT-GR-1', delivery_note_no='PORT-DN-1')
    data.update(changes)
    args = [arg for k, v in data.items() for arg in ('-v', f'{k}={v}')]
    return json.loads(psql(*args, '-f', str(SCRIPT)))

def status(value):
    query(f"UPDATE purchasing.purchase_order SET status='{value}',approved_by={actor} WHERE order_id={order}")

def state():
    return json.loads(query(f"""
SELECT json_build_array(
 (SELECT count(*) FROM purchasing.goods_receipt WHERE order_id={order}),
 (SELECT received_quantity FROM purchasing.purchase_order_line WHERE order_line_id={line}),
 (SELECT quantity_on_hand FROM inventory.stock_balance JOIN core.item USING(item_id)
  WHERE location_id={loc} AND item_code='HM-0002'),
 (SELECT COUNT(*) FROM inventory.stock_movement JOIN core.item USING(item_id)
  WHERE location_id={loc} AND item_code='HM-0002'));
"""))

base = state()
for value in ('DRAFT', 'CANCELLED', 'CLOSED'):
    status(value)
    assert call() == {'status':'error','reason':'purchase_order_not_open'}, value
    assert state() == base, value
print('PASS: DRAFT, CANCELLED and CLOSED rejected with no writes')

status('APPROVED')
assert call(received_on='2001-01-01')['reason'] == 'receipt_date_out_of_range'
assert call(received_on='2099-01-01')['reason'] == 'receipt_date_out_of_range'
assert call(accepted_quantity=11)['reason'] == 'quantity_exceeds_remaining'
assert call(accepted_quantity='NaN')['reason'] == 'invalid_quantity'
assert state() == base
print('PASS: early/future dates, over-receipt and invalid quantities rejected')

result = call()
assert result['status'] == 'posted', result
status('CLOSED')
assert call() == {'status':'already_posted', 'receipt_id':result['receipt_id']}
assert call(accepted_quantity=3)['reason'] == 'receipt_number_conflict'
assert state() == [1, 2, base[2]+2, base[3]+1]
print('PASS: approved receipt updates stock and running total once; replay survives order closure')

status('SENT')
with ThreadPoolExecutor(max_workers=4) as pool:
    items = list(pool.map(lambda _: call(receipt_no='PORT-GR-RACE', accepted_quantity=4), range(4)))
assert sorted(i['status'] for i in items) == ['already_posted']*3+['posted'], items
assert len({i['receipt_id'] for i in items}) == 1, items
assert state() == [2, 6, base[2]+6, base[3]+2]
print('PASS: four parallel retries share one receipt and one movement')

with ThreadPoolExecutor(max_workers=2) as pool:
    items = list(pool.map(lambda n: call(receipt_no=f'PORT-GR-LIMIT-{n}', accepted_quantity=3), range(2)))
assert sorted(i['status'] for i in items) == ['error','posted'], items
assert [i.get('reason') for i in items if i['status']=='error'] == ['quantity_exceeds_remaining'], items
assert state() == [3, 9, base[2]+9, base[3]+3]
print('PASS: competing distinct receipts cannot over-receive a line')
