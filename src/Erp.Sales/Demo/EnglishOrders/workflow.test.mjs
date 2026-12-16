import assert from 'node:assert/strict';
import { createServer } from 'node:http';
import { once } from 'node:events';
import { test } from 'node:test';
import { makeServer } from './server.mjs';
import { emptyKey, salesRoute, validKey } from './routes.js';

async function listen(srv) {
  srv.listen(0, '127.0.0.1');
  await once(srv, 'listening');
  return srv.address().port;
}
test('sales writes are allowlisted and login is not a keyed sales write', () => {
  assert.equal(salesRoute('POST', '/api/auth/login'), null);
  assert.equal(salesRoute('POST', '/api/sales-orders'), 'create');
  assert.equal(salesRoute('POST', '/api/sales-orders/9/lines'), 'add');
  assert.equal(salesRoute('PUT', '/api/sales-orders/9/lines/5'), 'edit');
  assert.equal(salesRoute('DELETE', '/api/sales-orders/9/lines/5'), 'remove');
  assert.equal(salesRoute('POST', '/api/sales-orders/9/confirmation'), 'confirm');
  assert.equal(salesRoute('POST', '/api/sales-orders/9/shipments'), null);
  assert.equal(salesRoute('POST', '/api/sales-orders/9/shipment-documents'), 'prepare-shipment');
  assert.equal(salesRoute('POST', '/api/sales-orders/9/shipment-documents/8/completion'), 'complete-shipment');
  assert.equal(salesRoute('POST', '/api/sales-orders/9/shipment-documents/8/responsibility'), 'reassign-shipment');
  assert.equal(salesRoute('POST', '/api/sales-orders/9/invoices'), 'invoice');
  assert.equal(salesRoute('POST', '/api/sales-orders/9/invoices/8/payments'), 'payment');
  assert.equal(salesRoute('POST', '/api/sales-orders/9/invoices/8/refunds'), null);
  assert.equal(salesRoute('POST', '/api/sales-orders/9/cancellation'), null);
  assert.equal(validKey(emptyKey), false);
  assert.equal(validKey(crypto.randomUUID()), true);
});
test('proxy preserves the exact operation key and payload, never forwards foreign writes', async t => {
  const seen = [];
  const api = createServer(async (req, res) => {
    if (req.url === '/api/system') {
      res.writeHead(200, { 'Content-Type': 'application/json' });
      res.end('{}');
      return;
    }
    let body = '';
    for await (const chunk of req) body += chunk;
    seen.push({ method: req.method, path: req.url, key: req.headers['idempotency-key'], authorization: req.headers.authorization, body });
    res.writeHead(201, { 'Content-Type': 'application/json', 'Idempotent-Replayed': 'true' });
    res.end('{"orderId":9}');
  });
  const apiPort = await listen(api); t.after(() => api.close());
  const proxy = makeServer({ apiPort });
  const base = 'http://127.0.0.1:' + await listen(proxy); t.after(() => proxy.close());
  const path = '/api/sales-orders/9/shipment-documents';
  const key = crypto.randomUUID();
  const authorization = 'Bearer synthetic-test-token';
  const body = '{ "quantity" : 1 }';
  const session = await (await fetch(base + '/api/ui-write-context')).json();
  const reload = await (await fetch(base + '/api/ui-write-context')).json();
  assert.equal(reload.id, session.id, 'the same API connection survives an app reload');
  const options = { method: 'POST', headers: { 'Content-Type': 'application/json', Authorization: authorization, 'Idempotency-Key': key, 'X-ERP-Write-Context': session.id }, body };
  const first = await fetch(base + path, options);
  const retry = await fetch(base + path, options);
  assert.equal(first.status, 201);
  assert.equal(retry.headers.get('idempotent-replayed'), 'true');
  assert.deepEqual(seen, [{ method: 'POST', path, key, authorization, body }, { method: 'POST', path, key, authorization, body }]);
  assert.equal((await fetch(base + path, { ...options, headers: { 'Content-Type': 'application/json' } })).status, 400);
  assert.equal((await fetch(base + path, { ...options, headers: { ...options.headers, 'Idempotency-Key': emptyKey } })).status, 400);
  assert.equal((await fetch(base + path, { ...options, headers: { ...options.headers, Origin: 'https://foreign.test' } })).status, 403);
  assert.equal((await fetch(base + '/api/sales-orders/9/invoices/8/refunds', options)).status, 404);
  assert.equal(seen.length, 2);
});


test('an unresolved operation cannot be forwarded when its API connection or UI proxy changes', async t => {
  let writes = 0;
  const api = createServer((req, res) => {
    if (req.url !== '/api/system') writes++;
    req.resume();
    res.writeHead(200, { 'Content-Type': 'application/json' });
    res.end('{}');
  });
  const apiPort = await listen(api); t.after(() => api.close());
  const proxy = makeServer({ apiPort });
  const base = 'http://127.0.0.1:' + await listen(proxy); t.after(() => proxy.close());
  const path = '/api/sales-orders/9/shipment-documents';
  const old = await (await fetch(base + '/api/ui-write-context')).json();
  const headers = { 'Content-Type': 'application/json', 'Idempotency-Key': crypto.randomUUID(), 'X-ERP-Write-Context': old.id };
  const write = async (host, usingHeaders) => fetch(host + path, { method: 'POST', headers: usingHeaders, body: '{}' });

  assert.equal((await write(base, headers)).status, 200);
  assert.equal(writes, 1);
  api.closeAllConnections();
  const disconnected = await write(base, headers);
  assert.ok([409, 502].includes(disconnected.status));
  assert.equal(writes, 1);

  const newer = await (await fetch(base + '/api/ui-write-context')).json();
  assert.notEqual(newer.id, old.id);
  const stale = await write(base, headers);
  assert.equal(stale.status, 409);
  assert.equal((await stale.json()).code, 'write_context_changed');
  assert.equal(writes, 1);

  const alternateProxy = makeServer({ apiPort });
  const alternate = 'http://127.0.0.1:' + await listen(alternateProxy); t.after(() => alternateProxy.close());
  const alternateContext = await (await fetch(alternate + '/api/ui-write-context')).json();
  assert.notEqual(alternateContext.id, newer.id);
  assert.equal((await write(alternate, headers)).status, 409);
  assert.equal(writes, 1);
});

test('idle keepalive preserves the verified socket but never rebinds a stale write', async t => {
  let heartbeat = 0, writes = 0;
  const api = createServer((req, res) => {
    if (req.url === '/api/system') heartbeat++; else writes++;
    req.resume();
    res.writeHead(200, { 'Content-Type': 'application/json' });
    res.end('{}');
  });
  api.keepAliveTimeout = 2500;
  api.keepAliveTimeoutBuffer = 0;
  const apiPort = await listen(api); t.after(() => api.close());
  const proxy = makeServer({ apiPort, keepAliveMillis: 100 });
  const base = 'http://127.0.0.1:' + await listen(proxy); t.after(() => proxy.close());
  const control = await (await fetch(base + '/api/ui-write-context')).json();
  const write = () => fetch(base + '/api/sales-orders/9/shipment-documents', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'Idempotency-Key': crypto.randomUUID(), 'X-ERP-Write-Context': control.id },
    body: '{}',
  });
  await new Promise(resolve => setTimeout(resolve, 2800));
  assert.ok(heartbeat >= 3);
  assert.equal((await write()).status, 200);
  assert.equal(writes, 1);
  api.closeAllConnections();
  await new Promise(resolve => setTimeout(resolve, 250));
  const stale = await write();
  assert.equal(stale.status, 409);
  assert.equal((await stale.json()).code, 'write_context_changed');
  assert.equal(writes, 1);
});
