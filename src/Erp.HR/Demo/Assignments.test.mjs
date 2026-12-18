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
      value: '7', min: '', validity: {valid: true}, dataset: {}, elements: [], options: [], children: [], reset() {},
      append(...children) { this.children.push(...children); },
      add(option) { this.options.push(option); },
      replaceChildren(...children) { this.children = children; this.options = []; },
      checkValidity() { return true; }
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
    Option: class { constructor(text, value) {this.text=text;this.value=value;} },
    document: { getElementById: node, createElement() { return {children: [], append(...children) { this.children.push(...children); }}; } },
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
  p.run('optionsRefresh=async()=>{model={today:"2026-12-13",historyEmployees:[]};}; refreshEmployeeRecords=async(_expected,verified)=>{verified?.();return {assignment:true,employment:true,timeline:true};}; refreshFormer=async()=>{};');
  if(readback){
    p.node('history-employee').value=String(successfulHire.employeeId);
    p.run( 'refreshEmployeeRecords=async(expected,verified)=>{let employment=false;try{if(expected!==undefined){const periods=await request("/api/hr/employments/89/history");employment=periods.some(p=>p.employmentId===expected);}}catch{} if(employment)verified?.();return {assignment:true,employment,timeline:true};};' );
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
  assert.match(second.node('employment-notice').textContent,/Employee hired: E-0089.*Employee records updated/);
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

test('one employee selection loads both histories and supports no assignment', async () => {
  const paths=[];
  const p=preview(async path=>{
    paths.push(path);
    const data=path.includes('/status-history?')?{items:[],page:1,pageSize:20,total:0}:path.includes('/assignments/')?[]:[{
      employmentId:18,hiredOn:'2026-12-01',leftOn:null,status:'ACTIVE',statusLabel:'Active',statusEventId:0
    }];
    return {ok:true,json:async()=>data};
  });
  p.run('token="demo"; model={today:"2026-12-13",historyEmployees:[{id:7,label:"Sample Employee",code:"E-0007"}]};');
  await p.run('refreshEmployeeRecords()');
  assert.deepEqual(paths,['/api/hr/assignments/history/7','/api/hr/employments/7/history','/api/hr/employments/7/status-history?page=1&pageSize=20']);
  assert.match(p.node('status-history-notice').textContent,/No temporary employment status changes recorded/);
  assert.equal(p.node('empty').hidden,false);
  assert.equal(p.node('employment-table').hidden,false);
  assert.match(p.node('employment-history-title').textContent,/Sample Employee/);
  assert.match(p.node('history-title').textContent,/Sample Employee/);
  assert.equal(p.node('current-employment-status').textContent,'Current status: Active');
  assert.equal(p.run('openEmployment.employmentId'),18);
  assert.equal(p.run('openEmployment.expectedStatusEventId'),0);
});

test('status submit uses the read version and disables legacy responses without a version', async () => {
  let version;
  const p=preview(async()=>({ok:true,json:async()=>[{
    employmentId:18,hiredOn:'2026-12-01',leftOn:null,status:'ON_LEAVE',statusLabel:'On leave',statusEventId:version
  }]}));
  p.run('token="demo"; model={today:"2026-12-13"}; let submitted=null; saveStatus=attempt=>{submitted=attempt;};');
  await p.run('readEmployment({employeeId:7,label:"Sample"})');
  assert.equal(p.run('openEmployment'),null);
  assert.match(p.node('employment-history-notice').textContent,/status version could not be verified/);
  p.node('new-employment-status').value='ACTIVE';
  p.node('status-form').onsubmit({preventDefault(){}});
  assert.equal(p.run('submitted'),null);

  version=27;
  await p.run('readEmployment({employeeId:7,label:"Sample"})');
  p.node('new-employment-status').value='ACTIVE';
  p.node('status-form').onsubmit({preventDefault(){}});
  assert.deepEqual(JSON.parse(p.run('submitted.body')),{status:'ACTIVE',expectedEmploymentId:18,expectedStatus:'ON_LEAVE',expectedStatusEventId:27});
});

test('temporary status only offers valid transitions for current periods', () => {
  const p=preview(async()=>{throw new Error('unexpected request');});
  const options=status=>JSON.parse(p.run(`JSON.stringify(employmentStatusChoices({status:"${status}",hiredOn:"2026-12-01",leftOn:null},"2026-12-13"))`));
  assert.deepEqual(options('ACTIVE').map(row=>row[0]),['ON_LEAVE','SUSPENDED']);
  assert.deepEqual(options('ON_LEAVE').map(row=>row[0]),['ACTIVE']);
  assert.deepEqual(options('SUSPENDED').map(row=>row[0]),['ACTIVE']);
  assert.deepEqual(options('TERMINATED'),[]);
  assert.equal(p.run('employmentStatusChoices({status:"ACTIVE",hiredOn:"2026-12-14"},"2026-12-13").length'),0);
});

test('timed out status change freezes other writes and retries the exact request', async () => {
  const requests=[];
  const p=preview((path,options)=>{
    requests.push({path,body:options.body,key:options.headers.get('Idempotency-Key')});
    if(requests.length===1)return stall(options.signal);
    return Promise.resolve({ok:true,json:async()=>({employmentId:18,leftOn:null,status:'ON_LEAVE',statusLabel:'On leave'})});
  });
  p.run('token="demo"; optionsRefresh=async()=>{}; refreshEmployeeRecords=async()=>({assignment:true,employment:true,timeline:true});');
  const started=p.run(`saveStatus({version:loginVersion,key:"same-status-key",employeeId:7,employmentId:18,
     status:"ON_LEAVE",body:'{"status":"ON_LEAVE","expectedEmploymentId":18,"expectedStatus":"ACTIVE","expectedStatusEventId":0}'})`);
  p.expire();
  await started;
  assert.equal(p.node('status-retry').hidden,false);
  assert.equal(p.node('hire-save').disabled,true);
  assert.equal(p.node('history-employee').disabled,true);
  await p.run('saveStatus(statusAttempt)');
  assert.deepEqual(requests,[requests[0],requests[0]]);
  assert.equal(requests[0].path,'/api/hr/employments/7/status');
  assert.equal(p.node('status-retry').hidden,true);
  assert.match(p.node('status-notice').textContent,/On leave/);
});

test('stale status refreshes the selected records without retrying a write', async () => {
  const writes=[];
  const p=preview((path,options)=>{
    writes.push({path,body:options.body});
    return Promise.resolve({ok:false,status:409,json:async()=>({code:'employment_status_stale',title:'Stale employment'})});
  });
  p.run('token="demo"; let refreshed=0; refreshEmployeeRecords=async()=>{refreshed++;return true;};');
  await p.run(`saveStatus({version:loginVersion,key:"stale-status-key",employeeId:7,employmentId:18,
    status:"ON_LEAVE",body:'{"status":"ON_LEAVE","expectedEmploymentId":18,"expectedStatus":"ACTIVE","expectedStatusEventId":0}'})`);
  assert.equal(writes.length,1);
  assert.equal(p.run('refreshed'),1);
  assert.equal(p.node('status-retry').hidden,true);
  assert.match(p.node('status-notice').textContent,/choose again; nothing was saved/);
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

test('employee records report assignment, exact employment period and timeline separately', async()=>{
  const p=preview(async path=>path.includes('/assignments/')?
    {ok:true,json:async()=>[]}:
    {ok:false,status:502,json:async()=>({title:'Unavailable'})});
  p.run('token="demo"; model={today:"2026-12-13",historyEmployees:[{id:7,label:"Test",code:"E-0007"}]};');
  assert.deepEqual(JSON.parse(await p.run('refreshEmployeeRecords(18).then(JSON.stringify)')),
    {assignment:true,employment:false,timeline:false});
  assert.match(p.node('employment-history-notice').textContent,/could not load/);
  const q=preview(async path=>({ok:true,json:async()=>path.includes('/assignments/')?[]:[
    {employmentId:19,status:"ACTIVE",leftOn:null,hiredOn:"2026-12-01"}
  ]}));
  q.run('token="demo"; model={today:"2026-12-13",historyEmployees:[{id:7,label:"Test",code:"E-0007"}]};');
  assert.deepEqual(JSON.parse(await q.run('refreshEmployeeRecords(18).then(JSON.stringify)')),
    {assignment:true,employment:false,timeline:false});
  assert.deepEqual(JSON.parse(await q.run('refreshEmployeeRecords(19).then(JSON.stringify)')),
    {assignment:true,employment:true,timeline:false});
});


test('status timeline paginates for the selected employee and reports partial loading errors', async () => {
  const paths=[];
  const row={statusEventId:3,employmentId:18,actorEmployeeId:5,actorEmployeeNo:'E-0005',previousStatus:'ACTIVE',newStatus:'ON_LEAVE',previousStatusLabel:'Server previous label',newStatusLabel:'Server new label',occurredAt:'2026-12-13T11:00:00Z'};
  const p=preview(async path=>{
    paths.push(path);
    if(path.startsWith('/api/hr/employments/8/'))throw new Error('offline');
    return {ok:true,json:async()=>({items:[row],page:path.includes('page=2')?2:1,pageSize:20,total:21})};
  });
  p.run('token="demo";');
  assert.equal(await p.run('loadTimeline({employeeId:7,label:"Employee One"},1)'),true);
  assert.equal(p.node('status-history-table').hidden,false);
  assert.deepEqual(p.node('status-history-rows').children[0].children.slice(2,4).map(cell=>cell.textContent),
    ['Server previous label','Server new label']);
  assert.equal(p.node('status-history-prev').disabled,true);
  assert.equal(p.node('status-history-next').disabled,false);
  assert.equal(await p.run('loadTimeline(timelineEmployee,2)'),true);
  assert.equal(p.node('status-history-prev').disabled,false);
  assert.equal(p.node('status-history-next').disabled,true);
  assert.equal(paths[1],'/api/hr/employments/7/status-history?page=2&pageSize=20');
  assert.equal(await p.run('loadTimeline({employeeId:8,label:"Employee Two"},1)'),false);
  assert.equal(p.node('status-history-table').hidden,true);
  assert.match(p.node('status-history-title').textContent,/Employee Two/);
  assert.match(p.node('status-history-notice').textContent,/could not load/);
});


test('a saved status stays confirmed when only the timeline fails; timeline reload does not post again',async()=>{
  const requests=[];
  let failTimeline=true;
  const row={statusEventId:3,employmentId:18,actorEmployeeId:5,actorEmployeeNo:'E-0005',previousStatus:'ACTIVE',newStatus:'ON_LEAVE',previousStatusLabel:'Server previous label',newStatusLabel:'Server new label',occurredAt:'2026-12-13T11:00:00Z'};
  const period={employmentId:18,hiredOn:'2026-12-01',leftOn:null,status:'ON_LEAVE',statusLabel:'On leave'};
  const p=preview(async(path,options)=>{
    requests.push({path,method:options.method??'GET'});
    if(path==='/api/hr/employments/7/status')return {ok:true,json:async()=>period};
    if(path.includes('/assignments/history/'))return {ok:true,json:async()=>[]};
    if(path.includes('/status-history?'))return failTimeline
      ? {ok:false,status:503,json:async()=>({title:'Report unavailable'})}
      : {ok:true,json:async()=>({items:[row],page:1,pageSize:20,total:1})};
    return {ok:true,json:async()=>[period]};
  });
  p.run('token="demo"; model={today:"2026-12-13",historyEmployees:[{id:7,label:"Test",code:"E-0007"}]}; optionsRefresh=async()=>{};');
  await p.run(`saveStatus({version:loginVersion,key:"one-status-save",employeeId:7,employmentId:18,
    status:"ON_LEAVE",body:'{"status":"ON_LEAVE","expectedEmploymentId":18,"expectedStatus":"ACTIVE","expectedStatusEventId":0}'})`);
  assert.equal(p.run('statusAttempt'),null);
  assert.equal(p.node('status-retry').hidden,true);
  assert.equal(p.node('status-history-retry').hidden,false);
  assert.match(p.node('status-notice').textContent,/Employment status saved: On leave.*timeline could not refresh.*Reload status timeline/);
  assert.doesNotMatch(p.node('status-notice').textContent,/not confirmed|records updated/i);
  failTimeline=false;
  await p.run('$("status-history-retry").onclick()');
  assert.equal(requests.filter(req=>req.method==='POST').length,1);
  assert.equal(requests.filter(req=>req.path.includes('/status-history?')).length,2);
  assert.equal(p.node('status-history-retry').hidden,true);
  assert.match(p.node('status-notice').textContent,/Employment status saved: On leave/);
  assert.doesNotMatch(p.node('status-notice').textContent,/could not refresh/);
});

test('exact hire readback clears recovery independently of failed assignment and unauthorized timeline reads',async()=>{
  const storage=new Map(), requests=[];
  const p=preview(async(path,options)=>{
    requests.push({path,method:options.method??'GET'});
    if(path==='/api/hr/employments')return {ok:true,json:async()=>successfulHire};
    if(path==='/api/hr/employments/89/history')return {ok:true,json:async()=>[
      {employmentId:91,hiredOn:'2026-12-13',leftOn:null,status:'ACTIVE'}
    ]};
    if(path.includes('/status-history?'))return {ok:false,status:401,json:async()=>({title:'Timeline unavailable'})};
    return {ok:false,status:503,json:async()=>({title:'Assignment history unavailable'})};
  },storage);
  p.run('token="demo"; verifiedAccount=19; model={today:"2026-12-13",historyEmployees:[{id:89,label:"New hire",code:"E-0089"}]}; refreshFormer=async()=>{}; optionsRefresh=async()=>{};');
  p.node('first-name').value='Test';
  p.node('last-name').value='Hire';
  p.node('hire-date').value='2026-12-13';
  await p.run('$("hire-form").onsubmit({preventDefault(){}})');
  assert.equal(requests.filter(req=>req.method==='POST').length,1);
  assert.equal(storage.size,0);
  assert.equal(p.run('employmentAttempt'),null);
  assert.equal(p.node('employment-retry').hidden,true);
  assert.match(p.node('employment-notice').textContent,/Employee hired: E-0089.*assignment history.*status timeline/);
  assert.doesNotMatch(p.node('employment-notice').textContent,/Verification pending|Employee records updated/);
});

test('English department and position labels preserve dropdown codes, IDs, selection and exact fallbacks',()=>{
  const p=preview(async()=>{throw new Error('unexpected request');});
  p.run('options("department",[{id:7,label:"Depo ve Sevkiyat",code:"DEP"},{id:8,label:"Özel Ekip",code:"CUSTOM"}]);');
  p.run('options("position",[{id:7,label:"Depo Sorumlusu",code:"POS-09"}]);');
  p.run('options("employee",[{id:7,label:"İbrahim Aydın",code:"E-0007"}]);');
  assert.deepEqual(p.node('department').options.map(o=>[o.text,o.value]),[['Select a department',''],['Warehouse & Dispatch · DEP','7'],['Özel Ekip · CUSTOM','8']]);
  assert.deepEqual(p.node('position').options.map(o=>[o.text,o.value]),[['Select a position',''],['Warehouse Supervisor · POS-09','7']]);
  assert.deepEqual(p.node('employee').options.map(o=>[o.text,o.value]),[['Select an employee',''],['İbrahim Aydın · E-0007','7']]);
  assert.equal(p.node('department').value,'7');
  assert.equal(p.run('displayLabel("department","depo ve sevkiyat")'),'depo ve sevkiyat');
});

test('assignment history translates presentation fields only, keeping people, dates and returned state intact',async()=>{
  const records=[{department:"Depo ve Sevkiyat",position:"Depo Sorumlusu",supervisor:"Mehmet Yılmaz",startsOn:"2026-12-13",endsOn:null},
    {department:"Kalite Kontrol",position:"Kalite Kontrol Uzmanı",supervisor:null,startsOn:"2021-01-18",endsOn:"2026-12-12"}];
  const p=preview(async path=>{
    assert.equal(path,'/api/hr/assignments/history/7');
    return {ok:true,json:async()=>records};
  });
  p.run('token="demo";model={historyEmployees:[{id:7,label:"İbrahim Aydın"}]};');
  assert.equal(await p.run('history()'),true);
  assert.deepEqual(Array.from(p.node('rows').children,r=>Array.from(r.children,c=>c.textContent)),[
    ['Current','Warehouse & Dispatch','Warehouse Supervisor','Mehmet Yılmaz','2026-12-13','Open'],
    ['Closed','Quality Control','Quality Control Specialist','No supervisor','2021-01-18','2026-12-12']
  ]);
  assert.equal(p.node('history-title').textContent,'Assignment history · İbrahim Aydın');
  assert.equal(records[0].department,'Depo ve Sevkiyat');
  assert.equal(records[1].position,'Kalite Kontrol Uzmanı');
});

test('all known seed department and position labels are covered',()=>{
  const p=preview(async()=>{throw new Error('unexpected request');});
  const expected={
    department:[['Üretim','Manufacturing'],['Satış','Sales'],['Satın Alma','Purchasing'],['Muhasebe','Accounting'],
      ['Kalite Kontrol','Quality Control'],['Depo ve Sevkiyat','Warehouse & Dispatch'],['Yönetim','Management']],
    position:[['Genel Müdür','General Manager'],['Satış Müdürü','Sales Manager'],['Üretim Şefi','Production Supervisor'],
      ['Satın Alma Uzmanı','Purchasing Specialist'],['Marangoz Ustası','Master Carpenter'],['Muhasebe Uzmanı','Accounting Specialist'],
      ['Kalite Kontrol Uzmanı','Quality Control Specialist'],['Üretim Planlama Uzmanı','Production Planning Specialist'],
      ['Depo Sorumlusu','Warehouse Supervisor']]
  };
  for(const [kind,rows] of Object.entries(expected)){
    assert.equal(p.run(`seedLabels[${JSON.stringify(kind)}].size`),rows.length);
    for(const [name,label] of rows)
      assert.equal(p.run(`displayLabel(${JSON.stringify(kind)},${JSON.stringify(name)})`),label);
  }
});

const pickerData={today:'2026-12-13',
 employees:[{id:7,label:'Ibrahim',code:'E-0007',hiredOn:'2021-01-18'},{id:9,label:'Osman',code:'E-0009',hiredOn:'2018-08-13'}],
 departments:[{id:7,label:'Quality Control',code:'QC'},{id:9,label:'Warehouse',code:'WH'}],
 positions:[{id:7,label:'Specialist',code:'P-01'},{id:9,label:'Manager',code:'P-02'}],
 historyEmployees:[{id:7,label:'Ibrahim',code:'E-0007'}],
 supervisors:[{id:7,employeeId:7,label:'Ibrahim',code:'E-0007'},{id:9,employeeId:9,label:'Osman',code:'E-0009'}]};
test('required assignment pickers start blank and only intentionally selected IDs can be posted',async()=>{
 const p=preview(async()=>({ok:true,json:async()=>pickerData}));
 p.run('token="demo";verifiedAccount=4; submit=async attempt=>captured=attempt; let captured=null;');
 await p.run('optionsRefresh(true)');
 for(const id of ['employee','department','position','manager'])assert.equal(p.node(id).value,'');
 assert.equal(p.node('save').disabled,true);
 assert.equal(p.node('manager').disabled,true);
 const send=()=>p.run('$("form").onsubmit({preventDefault(){}});captured;');
 assert.equal(send(),null);
 p.node('employee').value='7';p.run('$("employee").onchange()');
 p.node('department').value='9';p.run('$("department").onchange()');
 assert.equal(p.node('save').disabled,true);
 assert.equal(send(),null);
 assert.deepEqual(p.node('manager').options.map(x=>x.value),['','9']);
 p.node('position').value='7';p.run('$("position").onchange()');
 assert.equal(p.node('save').disabled,false);
 assert.deepEqual(JSON.parse(send().body),{employeeId:7,departmentId:9,positionId:7,supervisorAssignmentId:null,startsOn:'2026-12-13'});
 await p.run('optionsRefresh()');
 assert.deepEqual(['employee','department','position'].map(id=>p.node(id).value),['7','9','7']);
 p.node('manager').value='9';p.node('employee').value='';p.run('$("employee").onchange()');
 assert.equal(p.node('manager').value,'');
 assert.equal(p.node('manager').disabled,true);
 assert.equal(p.node('save').disabled,true);
});

test('a removed required option resets to its placeholder and a late earlier response cannot restore it',async()=>{
 let late;
 let seen=0;
 const updated={...pickerData,departments:[pickerData.departments[0]]};
 const p=preview(async()=>{
   seen++;
   if(seen===2)return new Promise(resolve=>{late=()=>resolve({ok:true,json:async()=>pickerData});});
   return {ok:true,json:async()=>seen===1?pickerData:updated};
 });
 p.run('token="demo";verifiedAccount=4;');
 await p.run('optionsRefresh(true)');
 p.node('employee').value='7';p.node('department').value='9';p.node('position').value='7';
 const earlier=p.run('optionsRefresh()');
 await p.run('optionsRefresh()');
 assert.equal(p.node('department').value,'');
 assert.equal(p.node('save').disabled,true);
 late();await earlier;
 assert.equal(p.node('department').value,'');
 assert.deepEqual(p.node('department').options.map(x=>x.value),['','7']);
 assert.equal(p.node('employee').value,'7');
 assert.equal(p.node('position').value,'7');
});

test('successful refresh verifies the exact scoped assignment receipt without retrying the write',async()=>{
 let posts=0, response='error';
 const p=preview(async(path,req)=>{
   if(req.method==='POST'){
     posts++;
     return {ok:true,json:async()=>({assignmentId:24,employeeId:7})};
   }
   if(path==='/api/hr/assignments/history/7'){
     if(response==='error')return {ok:false,status:502,json:async()=>({title:'Unavailable'})};
     return {ok:true,json:async()=>[{assignmentId:response==='verified'?24:23,startsOn:'2026-12-13',endsOn:null}]};
   }
   if(path==='/api/hr/assignments/history/9')return {ok:true,json:async()=>[{assignmentId:24,startsOn:'2026-12-13',endsOn:null}]};
   throw new Error('unexpected '+path);
 });
 p.run('token="demo";verifiedAccount=4;model={historyEmployees:[{id:7,label:"Ibrahim",code:"E-0007"},{id:9,label:"Osman",code:"E-0009"}]}; optionsRefresh=async()=>{};readEmployment=async()=>true;loadTimeline=async()=>false;');
 await p.run('submit({version:loginVersion,key:"test",body:"{}",employeeId:7})');
 assert.match(p.node('notice').textContent,/Assignment saved \(#24\).*assignment history.*status timeline/);
 response='wrong';
 await p.run('$("refresh-history").onclick()');
 assert.match(p.node('report-notice').textContent,/not in this history/);
 assert.match(p.node('notice').textContent,/Could not refresh assignment history/);
 p.node('history-employee').value='9';
 await p.run('$("refresh-history").onclick()');
 assert.match(p.node('notice').textContent,/Could not refresh assignment history/);
 p.node('history-employee').value='7';
 response='verified';
 await p.run('$("refresh-history").onclick()');
 assert.match(p.node('notice').textContent,/Assignment saved \(#24\). Assignment history verified/);
 assert.match(p.node('notice').textContent,/status timeline could not refresh/);
 assert.doesNotMatch(p.node('notice').textContent,/Could not refresh assignment history/);
 assert.equal(posts,1);
});

test('a supervisor missing on the new date needs an explicit replacement or No supervisor before any save',async()=>{
 const requests=[];
 const all={...pickerData,supervisors:[...pickerData.supervisors,{id:12,employeeId:12,label:'New supervisor',code:'E-0012'}]};
 const p=preview(async(path)=>{
   requests.push(path);
   return {ok:true,json:async()=>path.includes('2026-12-05')?pickerData:all};
 });
 p.run('token="demo";verifiedAccount=4;submit=async attempt=>captured.push(attempt);let captured=[];');
 await p.run('optionsRefresh(true)');
 p.node('employee').value='7';
 p.run('$("employee").onchange()');
 p.node('department').value='9';p.node('position').value='7';
 p.node('manager').value='12';p.run('$("manager").onchange()');
 assert.equal(p.node('save').disabled,false);
 p.node('day').value='2026-12-05';
 const refreshing=p.run('$("day").onchange()');
 assert.equal(p.node('save').disabled,true);
 await refreshing;
 assert.notEqual(p.node('manager').value,'');
 assert.doesNotMatch(p.node('manager').value,/^\d+$/);
 assert.match(p.node('manager-notice').textContent,/no longer available.*No supervisor/);
 assert.equal(p.node('save').disabled,true);
 const sent=()=>p.run('$("form").onsubmit({preventDefault(){}});captured.length');
 assert.equal(sent(),0);
 // Returning to an old date or reloading options must not silently restore the old manager or None.
 p.node('day').value='2026-12-13';
 await p.run('$("day").onchange()');
 assert.equal(sent(),0);
 assert.equal(p.node('save').disabled,true);
 p.node('manager').value='9';p.run('$("manager").onchange()');
 assert.equal(p.node('manager-notice').hidden,true);
 assert.equal(sent(),1);
 assert.equal(JSON.parse(p.run('captured[0].body')).supervisorAssignmentId,9);
 // Removal due to another fresh options response (same employee/date) has the same policy.
 p.run('supervisors=[];showSupervisors();syncControls()');
 assert.equal(p.node('save').disabled,true);
 assert.equal(sent(),1);
 p.node('manager').value='';p.run('$("manager").onchange()');
 assert.equal(p.node('save').disabled,false);
 assert.equal(sent(),2);
 assert.equal(JSON.parse(p.run('captured[1].body')).supervisorAssignmentId,null);
 assert.deepEqual(requests,['/api/hr/assignments/options','/api/hr/assignments/options?startsOn=2026-12-05','/api/hr/assignments/options?startsOn=2026-12-13']);
});

test('switching to an earlier hire refetches an unchanged date that had been invalid',async()=>{
 const requests=[];
 const p=preview(async(path)=>{
   requests.push(path);
   return {ok:true,json:async()=>pickerData};
 });
 p.run('token="demo";verifiedAccount=4;');
 await p.run('optionsRefresh(true)');
 p.node('employee').value='7';p.run('$("employee").onchange()');
 p.node('department').value='9';p.node('position').value='7';
 p.node('day').value='2020-01-03';
 Object.defineProperty(p.node('day'),'validity',{
   get(){return {valid:!this.min||this.value>=this.min};}
 });
 await p.run('$("day").onchange()');
 assert.equal(p.node('save').disabled,true);
 assert.match(p.node('assignment-options-notice').textContent,/valid start date/);
 assert.equal(requests.length,1);
 p.node('employee').value='9';
 const refreshed=p.run('$("employee").onchange()');
 assert.equal(p.node('day').value,'2020-01-03');
 assert.equal(p.node('save').disabled,true);
 await refreshed;
 assert.equal(p.node('assignment-options-notice').hidden,true);
 assert.equal(p.node('save').disabled,false);
 assert.deepEqual(requests,['/api/hr/assignments/options','/api/hr/assignments/options?startsOn=2020-01-03']);
});

test('a stale refresh cannot restore a retired supervisor or bypass the choice after a newer result',async()=>{
 let finishOld;
 let reads=0;
 const p=preview(async()=>{
   reads++;
   if(reads===2)return new Promise(resolve=>{finishOld=()=>resolve({ok:true,json:async()=>pickerData});});
   return {ok:true,json:async()=>reads===1?pickerData:{...pickerData,supervisors:[]}};
 });
 p.run('token="demo";verifiedAccount=4;');
 await p.run('optionsRefresh(true)');
 p.node('employee').value='7';p.run('$("employee").onchange()');
 p.node('manager').value='9';p.run('$("manager").onchange()');
 p.node('department').value='9';p.node('position').value='7';
 const older=p.run('optionsRefresh()');
 await p.run('optionsRefresh()');
 finishOld();await older;
 assert.equal(p.node('manager').options.some(option=>option.value==='9'),false);
 assert.match(p.node('manager-notice').textContent,/no longer available/);
 assert.equal(p.node('save').disabled,true);
});
