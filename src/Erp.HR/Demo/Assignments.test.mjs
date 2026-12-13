import assert from 'node:assert/strict';
import { webcrypto } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { createContext, runInContext } from 'node:vm';

const html = readFileSync(new URL('./Assignments.html', import.meta.url), 'utf8');
const script = html.match(/<script>([\s\S]*?)<\/script>/)[1];

function preview(fetch, storage = new Map()) {
  const timers = new Map();
  const nodes = new Map();
  let lastId = 0;
  const node = id => {
    if (!nodes.has(id)) nodes.set(id, {
      value: '7', dataset: {}, elements: [], replaceChildren() {}, reset() {}, checkValidity() { return true; }
    });
    return nodes.get(id);
  };
  const ctx = createContext({
    AbortController, Headers, fetch, TextEncoder, crypto: webcrypto,
    sessionStorage: {
      getItem: key => storage.get(key) ?? null,
      setItem: (key, value) => storage.set(key, value),
      removeItem: key => storage.delete(key)
    },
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


test('uncertain rehire keeps the same route, key, and date until verified', async () => {
  const requests = [];
  const p = preview((path, options) => {
    requests.push({path, key: options.headers.get('Idempotency-Key'), body: options.body});
    if (requests.length === 1) return stall(options.signal);
    return Promise.resolve({ok:true,json:async()=>({employeeId:7,employmentId:11,employeeNo:'E-0007',hiredOn:'2026-12-13',status:'ACTIVE'})});
  });
  p.run('token="demo"; readEmployment=async()=>true; refreshFormer=async()=>{}; optionsRefresh=async()=>{};');
  const attempt = p.run(`saveEmployment({version:loginVersion,key:"unchanged",person:{employeeId:7},
   path:"/api/hr/employments/7/rehire",body:'{"hiredOn":"2026-12-13"}',hiredOn:'2026-12-13',label:'Demo'})`);
  p.expire();
  await attempt;
  assert.equal(p.node('employment-retry').hidden, false);
  assert.equal(p.node('hire-save').disabled, true);
  await p.run('saveEmployment(employmentAttempt)');
  assert.deepEqual(requests,[requests[0],requests[0]]);
  assert.match(p.node('employment-notice').textContent,/Employee rehired: E-0007/);
  assert.equal(p.node('employment-retry').hidden,true);
});

const successfulHire={employeeId:89,employmentId:91,employeeNo:'E-0089',hiredOn:'2026-12-13',status:'ACTIVE'};
function hireSession(storage, account, post, readback) {
  const p=preview(async (path, req) => {
    if (path==='/api/auth/login') return {ok:true,json:async()=>({accessToken:'test-session-secret'})};
    if (path==='/api/auth/me') {
      assert.equal(req.headers.get('Authorization'),'Bearer test-session-secret');
      return {ok:true,json:async()=>({userId:account})};
    }
    if(path==='/api/hr/employments/89/history'&&readback)return readback(req);
    assert.equal(path,'/api/hr/employments');
    return post(req);
  },storage);
  p.run('optionsRefresh=async()=>{model={today:"2026-12-13",historyEmployees:[]};}; history=async()=>true; readEmployment=async()=>true; refreshFormer=async()=>{};');
  if(readback){
    p.node('history-employee').value=String(successfulHire.employeeId);
    p.run( 'readEmployment=async (_,expected)=>{try{const periods=await request("/api/hr/employments/89/history");return periods.some(p=>p.employmentId===expected);}catch{return false;}};' );
  }
  p.login=()=>p.run('$("login").onsubmit({preventDefault(){}})');
  p.submit=(last='Unique Test Family')=>{
    p.node('first-name').value='Unique Test Given';
    p.node('last-name').value=last;
    p.node('work-email').value='private@example.test';
    p.node('work-phone').value='05000000001';
    return p.run('$("hire-form").onsubmit({preventDefault(){}})');
  };
  return p;
}

test('lost hire response recovers after same-account re-login in a reloaded tab without storing raw input',async()=>{
  const storage=new Map(), sent=[];
  let start;
  const started=new Promise(resolve=>{start=resolve;});
  const first=hireSession(storage,19, req=>{
    sent.push({key:req.headers.get('Idempotency-Key'),body:req.body});
    start();
    return stall(req.signal);
  });
  await first.login();
  const original=first.submit();
  await started;
  first.expire();
  await original;
  const data=[...storage.values()].join('');
  assert.deepEqual(Object.keys(JSON.parse(data)).sort(),['account','fingerprint','key']);
  assert.doesNotMatch(data,/Unique|private|05000000001|test-session-secret/);
  first.run('$("sign-out").onclick()');

  const second=hireSession(storage,19,req=>{
    sent.push({key:req.headers.get('Idempotency-Key'),body:req.body});
    return {ok:true,json:async()=>successfulHire};
  });
  await second.login();
  assert.equal(sent.length,1,'login never resends');
  assert.match(second.node('employment-notice').textContent,/Hire not confirmed/);
  await second.submit();
  assert.deepEqual(sent,[sent[0],sent[0]]);
  assert.match(second.node('employment-notice').textContent,/Employee hired: E-0089.*History updated/);
  assert.equal(storage.size,0);
});

test('foreign account and different input cannot submit while a pending hire exists',async()=>{
  const storage=new Map();
  const first=hireSession(storage,19,()=>Promise.reject(new Error('connection lost')));
  await first.login();
  await first.submit();
  assert.equal(storage.size,1);

  let posts=0;
  const foreign=hireSession(storage,20,()=>{posts++;throw new Error('unexpected request');});
  await foreign.login();
  await foreign.submit();
  assert.match(foreign.node('employment-notice').textContent,/Another account/);

  const changed=hireSession(storage,19,()=>{posts++;throw new Error('unexpected request');});
  await changed.login();
  await changed.submit('Different Test Family');
  assert.match(changed.node('employment-notice').textContent,/details differ/i);
  assert.equal(posts,0);
  assert.equal(storage.size,1);
});

test('hire 201 followed by expired history keeps recovery until verified same-account replay', async()=>{
  const storage=new Map(), writes=[];
  const post=req=>{
    writes.push({key:req.headers.get('Idempotency-Key'),body:req.body});
    return {ok:true,json:async()=>successfulHire};
  };
  const first=hireSession(storage,19,post,()=>({ok:false,status:401,json:async()=>({title:'Session ended'})}));
  await first.login();
  await first.submit();
  assert.equal(writes.length,1);
  assert.equal(storage.size,1);
  assert.match(first.node('notice').textContent,/recorded, but history was not verified/);
  const second=hireSession(storage,19,post,()=>({ok:true,json:async()=>[{employmentId:successfulHire.employmentId}]}));
  await second.login();
  assert.equal(writes.length,1,'re-login never writes');
  await second.submit();
  assert.deepEqual(writes,[writes[0],writes[0]]);
  assert.equal(storage.size,0);
});
