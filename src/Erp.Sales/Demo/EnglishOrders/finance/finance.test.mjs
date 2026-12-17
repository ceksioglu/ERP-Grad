import assert from 'node:assert/strict';
import { createServer } from 'node:http';
import { once } from 'node:events';
import { test } from 'node:test';
import { makeServer } from '../server.mjs';
import { invoiceDetailRoute, salesRoute } from '../routes.js';
import { idFrom, invoiceBalance, invoiceCommand, invoicePath, matchesFinanceWrite, paymentCommand, validInvoice } from './model.js';

const today = '2026-12-08';
const order = { orderId: 17, orderedOn: today, status: 'CONFIRMED', lines: [
  { orderLineId: 20, quantity: 4, unitPrice: 10, taxRate: 20 }, { orderLineId: 21, quantity: 2, unitPrice: 20, taxRate: 20 },
] };
const invoice = { orderId: 17, invoiceId: 48, invoiceNo: 'SI-X', status: 'ISSUED',
  issuedOn: today, dueOn: today, currencyCode: 'TRY', subtotalAmount: 15, taxAmount: 3, totalAmount: 18,
  lines: [{ orderLineId: 20, itemId: 2, lineNo: 1, quantity: 1.5, unitPrice: 10, taxRate: 20, subtotalAmount: 15, taxAmount: 3 }],
};
const field = source => key => source[key] ?? '';

test('finance request construction validates quantities, targets, date and cent precision', () => {
  const values = { invoiceNo: 'SI-X', issuedOn: today, dueOn: today, 'billed-20': '1,5', 'billed-21': '' };
  const issue = invoiceCommand(order, field(values), today);
  assert.deepEqual(issue, { path: '/api/sales-orders/17/invoices',
    body: { invoiceNo: 'SI-X', issuedOn: today, dueOn: today, lines: [{ orderLineId: 20, quantity: 1.5 }] } });
  for (const quantity of ['0', '5', '1.1111', '1e1', '-1']) {
    assert.throws(() => invoiceCommand(order, field({ ...values, 'billed-20': quantity }), today));
  }
  assert.throws(() => invoiceCommand(order, field({ ...values, dueOn: '2026-02-30' }), today));
  assert.throws(() => invoiceCommand(order, field({ ...values, 'billed-20': '' }), today));
  assert.throws(() => idFrom('2147483648'));
  assert.equal(invoicePath(17, idFrom('48')), '/api/sales-orders/17/invoices/48');
  const payment = paymentCommand(order, invoice, field({ paymentNo: 'PM-X', paidOn: today, amount: '5,10' }), today);
  assert.deepEqual(payment, { path: '/api/sales-orders/17/invoices/48/payments',
    body: { paymentNo: 'PM-X', paidOn: today, amount: 5.1 } });
  assert.throws(() => paymentCommand(order, { ...invoice, orderId: 18 }, field({ paidOn: today, amount: '5.10' }), today));
  assert.throws(() => paymentCommand(order, invoice, field({ paymentNo: 'PM-X', paidOn: today, amount: '5.101' }), today));
});
test('the UI cannot clear an unresolved write on a response for another target or request', () => {
  assert.equal(validInvoice(invoice, 17, 48), true);
  assert.equal(validInvoice(invoice, 17, 49), false);
  assert.equal(validInvoice(invoice, 18, 48), false);
  assert.equal(validInvoice({ ...invoice, lines: [], invoiceNo: '' }, 17), false);
  const issue = { type: 'invoice', orderId: 17, path: '/api/sales-orders/17/invoices',
    body: JSON.stringify({ invoiceNo: 'SI-X', issuedOn: today, dueOn: today, lines: [{ orderLineId: 20, quantity: 1.5 }] }) };
  assert.equal(matchesFinanceWrite(issue, invoice), true);
  assert.equal(matchesFinanceWrite(issue, { ...invoice, invoiceNo: 'SI-Y' }), false);
  assert.equal(matchesFinanceWrite(issue, { ...invoice, lines: [{ ...invoice.lines[0], quantity: 1.1 }] }), false);
  const payment = { type: 'payment', orderId: 17, path: '/api/sales-orders/17/invoices/48/payments',
    body: JSON.stringify({ paymentNo: 'PM-X', paidOn: today, amount: 5.1 }) };
  const receipt = { payment: { invoiceId: 48, paymentId: 19, paymentNo: 'PM-X', paidOn: today, amount: 5.1,
    currencyCode: 'TRY', reversesPaymentId: null }, invoiceTotal: 18, paidAmount: 5.1, balanceDue: 12.9 };
  assert.equal(matchesFinanceWrite(payment, receipt), true);
  assert.equal(matchesFinanceWrite(payment, { ...receipt, payment: { ...receipt.payment, invoiceId: 49 } }), false);
  assert.equal(matchesFinanceWrite(payment, { ...receipt, payment: { ...receipt.payment, amount: 6.1 } }), false);
});
async function listen(srv) {
  srv.listen(0, '127.0.0.1'); await once(srv, 'listening'); return srv.address().port;
}
test('finance proxy scopes invoice and payment reads and writes', async t => {
  const events = [];
  const api = createServer(async (req, res) => {
    let body = '';
    for await (const chunk of req) body += chunk;
    events.push({ method: req.method, path: req.url, key: req.headers['idempotency-key'], body, socket: req.socket });
    res.writeHead(req.method === 'POST' ? 201 : 200, { 'Content-Type': 'application/json' });
    res.end('{}');
  });
  const apiPort = await listen(api); t.after(() => api.close());
  const proxy = makeServer({ apiPort });
  const base = 'http://127.0.0.1:' + await listen(proxy); t.after(() => proxy.close());
  const lease = (await (await fetch(base + '/api/ui-write-context')).json()).id;
  const key = crypto.randomUUID();
  const body = '{ "paymentNo": "PM-X", "amount": 5.10 }';
  const headers = { 'Content-Type': 'application/json', 'Idempotency-Key': key, 'X-ERP-Write-Context': lease };
  const post = { method: 'POST', headers, body };
  const orderPath = '/api/sales-orders/17';
  const issuePath = orderPath + '/invoices';
  const read = issuePath + '/48';
  for (const path of [orderPath, read])
    assert.equal((await fetch(base + path, { headers: { 'X-ERP-Write-Context': lease } })).status, 200);
  assert.equal((await fetch(base + issuePath, post)).status, 201);
  for (let n = 0; n < 2; n++) assert.equal((await fetch(base + read + '/payments', post)).status, 201);
  assert.equal(events.length, 6);
  assert.ok(events.every(event => event.socket === events[0].socket));
  assert.deepEqual(events.slice(-2).map(event => [event.key,event.body]), [[key,body],[key,body]]);
  const historyHeaders = { 'X-ERP-Write-Context': lease };
  for (const path of [issuePath + '?page=1&pageSize=20', read + '/payments?page=2&pageSize=20']) {
    assert.equal((await fetch(base + path, { headers: historyHeaders })).status, 200);
    assert.equal(events.at(-1).path, path);
  }
  const foreignLease = crypto.randomUUID();
  assert.equal((await fetch(base + read, { headers: { 'X-ERP-Write-Context': foreignLease } })).status, 409);
  assert.equal((await fetch(base + read + '/payments', { ...post, headers: { ...headers,'X-ERP-Write-Context': foreignLease } })).status, 409);
  assert.equal((await fetch(base + issuePath + '?unknown=1')).status, 400);
  assert.equal((await fetch(base + issuePath + '?pageSize=201')).status, 400);
  assert.equal((await fetch(base + read + '/payments?beforeId=7')).status, 400);
  assert.equal((await fetch(base + issuePath + '?page=1&page=2')).status, 400);
  assert.equal((await fetch(base + read + '/payments', { headers: { 'X-ERP-Write-Context': foreignLease } })).status, 409);
  assert.equal((await fetch(base + read + '?limit=1')).status, 404);
  assert.equal((await fetch(base + read + '/refunds', post)).status, 404);
  assert.equal((await fetch(base + read + '/payments/5/reversals', post)).status, 404);
  assert.equal(events.length, 8);
  assert.equal(invoiceDetailRoute('GET', '/api/sales-orders/17/invoices/2147483648'), false);
  assert.equal(salesRoute('POST', '/api/sales-orders/17/invoices/2147483648/payments'), null);
});

test('current invoice balance comes from ERP and never falls back to the total or last payment', () => {
  assert.deepEqual(invoiceBalance({totalAmount: 120, paidAmount: 40.50, balanceDue: 79.50}), {paidAmount: 40.50, balanceDue: 79.50});
  assert.deepEqual(invoiceBalance({paidAmount: 120, balanceDue: 0}), {paidAmount: 120, balanceDue: 0});
  assert.deepEqual(invoiceBalance({paidAmount: 120, balanceDue: -5}), {paidAmount: 120, balanceDue: -5});
  assert.equal(invoiceBalance({totalAmount: 120}), null);
  assert.equal(invoiceBalance({paidAmount: 40.50, balanceDue: "79.50"}), null);
});


test('shipping receipt must identify the recorded movement and match the exact request', () => {
  const body = { orderLineId: 20, locationId: 3, quantity: 1, shippedOn: today };
  const sent = { type: 'ship', orderId: 17, body: JSON.stringify(body) };
  const receipt = { shipmentId: 6, movementId: 7, orderLineId: 20, locationId: 3, quantity: 1 };
  assert.equal(matchesFinanceWrite(sent, receipt), true);
  for (const mismatch of [{ quantity: 2 }, { orderLineId: 21 }, { locationId: 4 }, { movementId: null }, { shipmentId: 0 }])
    assert.equal(matchesFinanceWrite(sent, { ...receipt, ...mismatch }), false);
});

test('ERP availability bounds the displayed invoice quantity', () => {
  const source = { ...order, lines: [{ ...order.lines[0], progress: {
    orderedQuantity: 4, shippedQuantity: 1, remainingToShipQuantity: 3, availableToInvoiceQuantity: 1,
    canInvoice: true, canShip: true, invoiceAsOfDate: today,
  } }] };
  const values = { invoiceNo: 'SI-X', issuedOn: today, dueOn: today, 'billed-20': '1' };
  assert.equal(invoiceCommand(source, field(values), today).body.lines[0].quantity, 1);
  assert.throws(() => invoiceCommand(source, field({ ...values, 'billed-20': '2' }), today), /available to invoice/);
});
