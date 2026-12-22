import assert from 'node:assert/strict';
import { test } from 'node:test';
import { financeView } from './view.js';

class Node {
  children = []; attrs = new Map(); events = {}; dataset = {}; textContent = '';
  constructor(tagName) { this.tagName = tagName; }
  append(...children) { this.children.push(...children); }
  prepend(...children) { this.children.unshift(...children); }
  replaceChildren(...children) { this.children = children; }
  setAttribute(k, v) { this.attrs.set(k,v); }
  addEventListener(event, fn) { this.events[event] = fn; }
  get childElementCount() { return this.children.length; }
  descendants() { return this.children.flatMap(node => [node, ...node.descendants()]); }
  querySelectorAll() { return this.descendants().filter(node => node.dataset.invoiceId); }
  get words() { return [this.textContent, ...this.children.map(node => node.words)].filter(Boolean).join(' ').replace(/\u00a0/g, ' '); }
}

const fixture = (t, balanceDue, hooks = {}) => {
  const original = globalThis.document;
  globalThis.document = { createElement: tag => new Node(tag) };
  t.after(() => { globalThis.document = original; });
  const date = '2026-12-13';
  const invoice = {
    orderId: 1, invoiceId: 2, invoiceNo: 'INV-2', currencyCode: 'TRY', status: 'ISSUED',
    issuedOn: date, dueOn: date, subtotalAmount: 100, taxAmount: 20, totalAmount: 120, paidAmount: 40.5, balanceDue, lines: [],
  };
  const order = { orderId: 1, currencyCode: 'TRY', status: 'CONFIRMED', lines: [] };
  const actions = [], requests = [];
  const view = financeView({
    async request(path, options) {
      requests.push({path, options});
      const response = hooks.request?.(path, options, invoice);
      if (response !== undefined) return response;
      if (path.endsWith('/invoices?page=1&pageSize=20')) return { items: [invoice], page: 1, pageSize: 20, total: 1 };
      if (path.endsWith('/invoices/2')) return invoice;
      if (path.endsWith('/payments?page=1&pageSize=20')) return { page: 1, pageSize: 20, total: 21, items: [
        { invoiceId: 2, paymentId: 7, paymentNo: 'DEMO-P1', paidOn: date, amount: 40.5, currencyCode: 'TRY' },
        { invoiceId: 2, paymentId: 8, paymentNo: 'DEMO-R1', paidOn: date, amount: -1, currencyCode: 'TRY', paymentType: 'REFUND' },
      ] };
      if (path.endsWith('/payments?page=2&pageSize=20')) return { page: 2, pageSize: 20, total: 21,
        items:[{invoiceId:2,paymentId:3,paymentNo:'OLDER-PAYMENT',paidOn:date,amount:1,currencyCode:'TRY'}] };
      throw new Error('Unexpected read: ' + path);
    },
    openWrite: (...args) => actions.push(args), canWrite: () => true, getContext: hooks.getContext ?? (() => 'lease'),
    onExpired: hooks.onExpired ?? (() => assert.fail('unexpected timeout')),
  });
  const panel = view.attach(order);
  const settle = () => new Promise(resolve => setImmediate(resolve));
  const find = fn => panel.descendants().find(fn);
  return { find, actions, invoice, order, view, requests, settle, select: async () => {
    await settle();
    const row = find(node => node.dataset.invoiceId === '2');
    assert.equal(row.attrs.get('aria-pressed'), 'false');
    row.events.click();
    await settle();
    assert.equal(row.attrs.get('aria-pressed'), 'true');
  } };
};

test('selected invoice shows primary balance, separate taxes, accessible lookup and payment rows', async t => {
  const {find, select, actions, order, invoice} = fixture(t, 79.5);
  await select();
  assert.equal(find(n => n.className?.includes('finance-kpi-focus')).words, 'Outstanding balance TRY 79.50');
  assert.equal(find(n => n.className === 'finance-tax').words, 'Subtotal before VAT TRY 100.00 VAT TRY 20.00');
  assert.equal(find(n => n.tagName === 'details').children[0].words, 'Find invoice by ID');
  assert.match(find(n => n.className === 'finance-payment-row').words, /DEMO-P1 ID #7 Dec 13, 2026 TRY 40.50/);
  assert.ok(find(n => n.textContent === 'Refund'));
  const pay = find(n => n.textContent === 'Record payment');
  assert.equal(pay.disabled, false);
  pay.events.click();
  assert.deepEqual(actions, [['payment', order, invoice]]);
});

test('a settled invoice explains the disabled payment action', async t => {
  const {find, select} = fixture(t, 0);
  await select();
  assert.equal(find(n => n.textContent === 'Record payment').disabled, true);
  assert.ok(find(n => n.textContent === 'Nothing is due on this invoice.'));
});

test('payment history next and previous read shared pages without changing the selected invoice', async t => {
  const { find, select, actions } = fixture(t, 79.5);
  await select();
  find(n => n.textContent === 'Next payments').events.click();
  await new Promise(resolve => setImmediate(resolve));
  assert.ok(find(n => n.textContent === 'OLDER-PAYMENT'));
  assert.equal(find(n => n.textContent === 'Next payments'),undefined);
  find(n => n.textContent === 'Previous payments').events.click();
  await new Promise(resolve => setImmediate(resolve));
  assert.ok(find(n => n.textContent === 'DEMO-P1'));
  assert.deepEqual(actions,[]);
  assert.equal(find(n => n.dataset.invoiceId === '2').attrs.get('aria-pressed'),'true');
});

test('manual refresh restores an ordinary listed invoice with brand-new balance and payment history via GET only', async t => {
  const f = fixture(t, 79.5);
  await f.select();
  const picked = f.view.invoiceSelection();
  assert.deepEqual(picked, { orderId: 1, invoiceId: 2, context: 'lease', page: 1 });
  f.invoice.balanceDue = 0;
  f.invoice.paidAmount = 120;
  const boundary = f.requests.length;
  const panel = f.view.attach(f.order, { ...picked, isCurrent: () => true });
  assert.doesNotMatch(panel.words, /79.50/);
  await f.settle();
  assert.match(panel.words, /Outstanding balance TRY 0.00/);
  assert.match(panel.words, /DEMO-P1/);
  assert.equal(panel.descendants().find(n => n.textContent === 'Record payment').disabled, true);
  assert.deepEqual(f.requests.slice(boundary).map(r => r.path), [
    '/api/sales-orders/1/invoices?page=1&pageSize=20',
    '/api/sales-orders/1/invoices/2',
    '/api/sales-orders/1/invoices/2/payments?page=1&pageSize=20',
  ]);
  assert(f.requests.slice(boundary).every(r => !r.options.body && !r.options.method && r.options.context === 'lease'));
  assert.equal(f.actions.length, 0);
});

test('refreshed invoice list must still contain the selected ID; no cached detail or payment is shown', async t => {
  let removed = false;
  const f = fixture(t, 79.5, { request: path => removed && path.endsWith('/invoices?page=1&pageSize=20')
    ? { items: [], page: 1, pageSize: 20, total: 0 } : undefined });
  await f.select();
  const ordinary = f.view.invoiceSelection(), boundary = f.requests.length;
  removed = true;
  const panel = f.view.attach(f.order, { ...ordinary, isCurrent: () => true });
  await f.settle();
  assert.match(panel.words, /not in this refreshed list/);
  assert.doesNotMatch(panel.words, /79.50|Outstanding balance|Record payment/);
  assert.deepEqual(f.requests.slice(boundary).map(r => r.path), ['/api/sales-orders/1/invoices?page=1&pageSize=20']);
  assert.equal(f.view.invoiceSelection(), null);
});

test('late list completion cannot restore the selected invoice after actor/binding or order changes', async t => {
  let delayed = false, release, lease = 'lease', sameActor = true;
  const f = fixture(t, 79.5, {
    getContext: () => lease,
    request: (path, _options, invoice) => delayed && path.startsWith('/api/sales-orders/1/invoices?')
      ? new Promise(resolve => { release = () => resolve({ items: [invoice], page: 1, pageSize: 20, total: 1 }); })
      : path.startsWith('/api/sales-orders/3/invoices?') ? { items: [], page: 1, pageSize: 20, total: 0 } : undefined,
  });
  await f.select();
  const picked = f.view.invoiceSelection(), boundary = f.requests.length;
  delayed = true;
  const original = f.view.attach(f.order, { ...picked, isCurrent: () => sameActor && lease === picked.context });
  sameActor = false; lease = 'new-connection';
  const next = f.view.attach({ ...f.order, orderId: 3 });
  release();
  await f.settle();
  assert.doesNotMatch(original.words, /Outstanding balance|79.50/);
  assert.match(next.words, /No invoices for this order/);
  assert.deepEqual(f.requests.slice(boundary).map(r => r.path), [
    '/api/sales-orders/1/invoices?page=1&pageSize=20',
    '/api/sales-orders/3/invoices?page=1&pageSize=20',
  ]);
  assert.equal(f.view.invoiceSelection(), null);
});

for (const code of [401, 502]) test('invoice restore fails without showing its old balance on HTTP ' + code, async t => {
  let bad = false, expired = 0;
  const f = fixture(t, 79.5, {
    onExpired: () => expired++,
    request: path => bad && path.endsWith('/invoices/2')
      ? Promise.reject(Object.assign(new Error('ERP detail unavailable'), { status: code })) : undefined,
  });
  await f.select();
  const previous = f.view.invoiceSelection();
  bad = true;
  const panel = f.view.attach(f.order, { ...previous, isCurrent: () => true });
  await f.settle();
  assert.doesNotMatch(panel.words, /79.50|Outstanding balance|Record payment/);
  assert.equal(f.view.invoiceSelection(), null);
  if (code === 401) assert.equal(expired, 1);
  else assert.match(panel.words, /ERP detail unavailable/);
});

test('a listed invoice cancelled before refresh reopens as cancelled without a payment action', async t => {
  const f = fixture(t, 79.5);
  await f.select();
  const previous = f.view.invoiceSelection();
  f.invoice.status = 'CANCELLED';
  const panel = f.view.attach(f.order, { ...previous, isCurrent: () => true });
  await f.settle();
  assert.match(panel.words, /Cancelled/);
  assert.doesNotMatch(panel.words, /Record payment/);
});

test('restoring the selected invoice reconciles its confirmed receipt by GET without forwarding an operation key', async t => {
  const f = fixture(t, 79.5, { request: path => path.endsWith('/invoices/2/payments/7')
    ? { invoiceId: 2, paymentId: 7, paymentNo: 'VERIFIED-SAVED', currencyCode: 'TRY', amount: 40.50, paidOn: '2026-12-13' } : undefined });
  await f.select();
  const previous = f.view.invoiceSelection(), boundary = f.requests.length;
  const panel = f.view.attach(f.order, {
    ...previous, receipt: { orderId: 1, invoiceId: 2, paymentId: 7, context: 'lease' }, isCurrent: () => true,
  });
  await f.settle();
  assert.match(panel.words, /VERIFIED-SAVED.*Recovered from the ERP payment record/);
  assert(f.requests.slice(boundary).some(r => r.path.endsWith('/invoices/2/payments/7')));
  assert(f.requests.slice(boundary).every(r => !r.options.method && !r.options.key && !r.options.body));
  assert.equal(f.actions.length, 0);
});

test('receipt-only 502 preserves fresh balance and payment history, without stale receipt or any write', async t => {
  const f = fixture(t, 79.5, { request: path => {
    if (path.endsWith('/invoices/2/payments/7')) throw Object.assign(new Error('Receipt unavailable'), {status:502});
  } });
  await f.select();
  const previous = f.view.invoiceSelection(), boundary = f.requests.length;
  f.invoice.balanceDue = 59.5;
  const panel = f.view.attach(f.order, {
    ...previous, receipt:{orderId:1, invoiceId:2, paymentId:7, context:'lease'}, isCurrent:() => true
  });
  await f.settle();
  assert.match(panel.words, /Outstanding balance TRY 59\.50/);
  assert.match(panel.words, /Payment history.*DEMO-P1/);
  assert.match(panel.words, /saved payment receipt could not be refreshed/);
  assert.doesNotMatch(panel.words, /79\.50|Payment verified in the ERP|Recovered from the ERP payment record/);
  assert(f.requests.slice(boundary).every(r => !r.options.body && !r.options.method && !r.options.key));
  assert.equal(f.actions.length, 0);
});

test('stalled receipt does not stall invoice/history; stale receipt after re-select is ignored', async t => {
  let finish;
  const f = fixture(t, 59.5, {request: path => path.endsWith('/invoices/2/payments/7')
    ? new Promise(resolve => { finish = resolve; }) : undefined});
  await f.select();
  const previous = f.view.invoiceSelection();
  const panel = f.view.attach(f.order,{
    ...previous,receipt:{orderId:1,invoiceId:2,paymentId:7,context:'lease'},isCurrent:()=>true,
  });
  await f.settle();
  assert.match(panel.words,/Outstanding balance TRY 59\.50/);
  assert.match(panel.words,/DEMO-P1/);
  assert.match(panel.words,/Checking the saved payment receipt/);
  panel.descendants().find(n => n.dataset.invoiceId === '2').events.click();
  await f.settle();
  finish({invoiceId:2,paymentId:7,paymentNo:'STALE-RECEIPT',currencyCode:'TRY',amount:40.5});
  await f.settle();
  assert.match(panel.words,/Outstanding balance TRY 59\.50/);
  assert.doesNotMatch(panel.words,/STALE-RECEIPT|Checking the saved payment receipt/);
});

for (const mode of ['mismatch','401']) test('optional receipt '+mode+' cannot present an unverified receipt', async t => {
  let expired=0;
  const f=fixture(t,59.5,{
    onExpired:()=>{expired++;},
    request:path=>{
      if(!path.endsWith('/invoices/2/payments/7')) return undefined;
      if(mode==='401') throw Object.assign(new Error('Expired'),{status:401});
      return {invoiceId:2,paymentId:9,paymentNo:'WRONG-RECEIPT',currencyCode:'TRY',amount:40.5};
    }
  });
  await f.select();
  const previous=f.view.invoiceSelection();
  const panel=f.view.attach(f.order,{
    ...previous,receipt:{orderId:1,invoiceId:2,paymentId:7,context:'lease'},isCurrent:()=>true
  });
  await f.settle();
  assert.doesNotMatch(panel.words,/WRONG-RECEIPT|Payment verified in the ERP/);
  assert.equal(expired, mode==='401' ? 1 : 0);
  if(mode==='mismatch') assert.match(panel.words,/saved payment receipt could not be refreshed/);
});
