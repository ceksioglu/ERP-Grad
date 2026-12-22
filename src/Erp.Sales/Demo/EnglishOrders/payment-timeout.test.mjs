import assert from 'node:assert/strict';
import { test } from 'node:test';
import { createServer } from 'node:http';
import { once } from 'node:events';
import { makeServer } from './server.mjs';
import { withRequestDeadline } from './request-deadline.js';
import { retainPending } from './write-state.js';

const stall = signal => signal.aborted
  ? Promise.reject(signal.reason)
  : new Promise((_, reject) => signal.addEventListener('abort', () => reject(signal.reason), { once: true }));

test('a browser deadline unblocks a stalled response and keeps a payment outcome uncertain', async () => {
  await assert.rejects(withRequestDeadline(stall, undefined, 20), err => {
    assert.equal(err.code, 'request_timeout');
    assert.equal(retainPending(false, err.status, err.code), true);
    return true;
  });
  const cancelled = new AbortController();
  const result = withRequestDeadline(stall, cancelled.signal, 100);
  cancelled.abort();
  await assert.rejects(result, err => err.name === 'AbortError' && err.code !== 'request_timeout');
});

async function fixture(t, requestMillis, hang) {
  const seen = [];
  const saved = new Map();
  const listen = async server => {
    server.listen(0, '127.0.0.1');
    await once(server, 'listening');
    t.after(() => { server.closeAllConnections(); server.close(); });
    return server.address().port;
  };
  let settle, recorded;
  const accepted = new Promise(resolve => { recorded = resolve; });
  const answered = new Promise(resolve => { settle = resolve; });
  const apiPort = await listen(createServer(async (req, res) => {
    res.setHeader('Content-Type', 'application/json');
    if (req.url === '/api/system') return res.end('{}');
    let body = '';
    for await (const chunk of req) body += chunk;
    const key = req.headers['idempotency-key'];
    seen.push({ key, body });
    const replay = saved.has(key);
    if (!replay) saved.set(key, { paymentId: 77 });
    if (!replay) {
      recorded();
      if (hang === 'upstream') return; // Proxy must cancel; the connection is no longer verified.
      if (hang === 'client') await new Promise(resolve => setTimeout(resolve, 80));
    }
    if (replay) res.setHeader('Idempotent-Replayed', 'true');
    res.writeHead(201);
    res.end(JSON.stringify(saved.get(key)), settle);
  }));
  const base = 'http://127.0.0.1:' + await listen(makeServer({ apiPort, requestMillis }));
  assert.equal((await fetch(base + '/request-deadline.js')).status, 200);
  const lease = (await (await fetch(base + '/api/ui-write-context')).json()).id;
  const path = '/api/sales-orders/9/invoices/8/payments';
  const key = crypto.randomUUID();
  const body = JSON.stringify({ paymentNo: 'MOCK-77', amount: 79.50, paidOn: '2026-12-13' });
  const pay = signal => fetch(base + path, { method: 'POST', signal, body, headers: {
    'Content-Type': 'application/json', 'Idempotency-Key': key, 'X-ERP-Write-Context': lease,
  }});
  return { accepted, answered, pay, saved, seen, key, body, base, lease };
}

test('same browser attempt can reconcile a lost response on the same ERP connection', async t => {
  const f = await fixture(t, 2_000, 'client');
  const cancellation = new AbortController();
  const dropped = f.pay(cancellation.signal);
  await f.accepted;
  cancellation.abort();
  await assert.rejects(dropped, err => err.name === 'AbortError');
  await f.answered;
  const replay = await f.pay();
  assert.equal(replay.status, 201);
  assert.equal(replay.headers.get('Idempotent-Replayed'), 'true');
  assert.deepEqual(await replay.json(), { paymentId: 77 });
  assert.equal(f.saved.size, 1);
  assert.deepEqual(f.seen, [{ key: f.key, body: f.body }, { key: f.key, body: f.body }]);
});

test('timed-out upstream never sends the unresolved payment to a replacement connection', async t => {
  const f = await fixture(t, 150, 'upstream');
  const timedOut = await f.pay();
  assert.equal(timedOut.status, 502);
  assert.equal((await timedOut.json()).code, 'api_unavailable');
  const fresh = (await (await fetch(f.base + '/api/ui-write-context')).json()).id;
  assert.notEqual(fresh, f.lease);
  const blocked = await f.pay();
  assert.equal(blocked.status, 409);
  assert.equal((await blocked.json()).code, 'write_context_changed');
  assert.equal(f.seen.length, 1);
  assert.equal(f.saved.size, 1);
});
