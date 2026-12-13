import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { createContext, runInContext } from 'node:vm';

const html = readFileSync(new URL('./Assignments.html', import.meta.url), 'utf8');
const script = html.match(/<script>([\s\S]*?)<\/script>/)[1];

function preview(fetch) {
  const timers = new Map();
  const nodes = new Map();
  let lastId = 0;
  const node = id => {
    if (!nodes.has(id)) nodes.set(id, {
      value: '7', dataset: {}, elements: [], replaceChildren() {}
    });
    return nodes.get(id);
  };
  const ctx = createContext({
    AbortController, Headers, fetch,
    document: { getElementById: node },
    setTimeout(fn, ms) { timers.set(++lastId, {fn, ms}); return lastId; },
    clearTimeout(id) { timers.delete(id); }
  });
  const run = expression => runInContext(expression, ctx);
  run(script);
  return { node, run, timers, expire() {
    const earliest = timers.values().next().value;
    assert.equal(earliest?.ms, 10_000);
    earliest.fn();
  }};
}

function stall(signal) {
  if (signal.aborted) return Promise.reject(signal.reason);
  return new Promise((_, reject) => signal.addEventListener('abort', () => reject(signal.reason), {once: true}));
}

test('timed-out login re-enables sign-in', async () => {
  const p = preview((_path, {signal}) => stall(signal));
  const pending = p.run('$("login").onsubmit({preventDefault(){}})');
  assert.equal(p.node('sign-in').disabled, true);
  p.expire();
  await pending;
  assert.equal(p.node('sign-in').disabled, false);
  assert.match(p.node('notice').textContent, /timed out/i);
  assert.equal(p.timers.size, 0);
});

test('deadline covers a stalled response body and clears its timer', async () => {
  let reading;
  const bodyStarted = new Promise(resolve => { reading = resolve; });
  const p = preview((_path, {signal}) => Promise.resolve({ok: true, json() {
    reading();
    return stall(signal);
  }}));
  const pending = p.run('request("/api/hr/assignments/options")');
  await bodyStarted;
  p.expire();
  await assert.rejects(pending, /timed out/i);
  assert.equal(p.timers.size, 0);
});

test('timed-out save unlocks retry and reuses exact key and body', async () => {
  const requests = [];
  const p = preview((_path, options) => {
    requests.push({key: options.headers.get('Idempotency-Key'), body: options.body});
    if (requests.length === 1) return stall(options.signal);
    return Promise.resolve({ok: true, json: async () => ({assignmentId: 10, employeeId: 7})});
  });
  p.run('token="demo"; model={historyEmployees:[],employees:[]}; optionsRefresh=async()=>{}; history=async()=>true;');
  const attempt = p.run('submit({version:loginVersion,key:"fixed-demo-uuid",body:\'{"employeeId":7}\',employeeId:7})');
  assert.equal(p.node('sign-out').disabled, true);
  p.expire();
  await attempt;
  assert.equal(p.node('sign-out').disabled, false);
  assert.equal(p.node('retry').hidden, false);
  assert.equal(p.node('retry').disabled, false);
  assert.match(p.node('notice').textContent, /save not confirmed/i);
  await p.run('submit(pending)');
  assert.equal(requests.length, 2);
  assert.deepEqual(requests[1], requests[0]);
  assert.match(p.node('notice').textContent, /Assignment saved \(#10\)/);
  assert.equal(p.node('retry').hidden, true);
  assert.equal(p.timers.size, 0);
});
