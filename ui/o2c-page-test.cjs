// Exercises the actual O2C page script across browser-page reloads and split POST/GET failures.
const assert = require("node:assert/strict");
const fs = require("node:fs");
const vm = require("node:vm");
const path = require("node:path");
const script=fs.readFileSync(path.join(__dirname,"o2c.html"),"utf8").split("<script>")[1].split("</script>")[0];
const dto=(run="run-a",balance=5)=>({
 demo_run:run, lines:[{order_line_id:11,order_id:1,order_no:"SO-1",line_no:1,item_id:3,item_code:"I1",remaining:4,unit_of_measure:"ea"}],
 stock:[{item_id:3,location_id:21,location_name:"WH",balance}],shipments:[]
});
function fakePage(storage, routes, {failStorage=false}={}){
 const ids=new Map();
 function element(value=""){
  return {value,textContent:"",options:[],classList:{toggle(){}},replaceChildren(...options){
   this.options=options;this.value=options[0]?.value??"";},append(){}};
 }
 const get=id=>{if(!ids.has(id))ids.set(id,element(id==="quantity"?"2":""));return ids.get(id)};
 const calls=[];
 const api=vm.createContext({
  document:{getElementById:get,createElement:()=>element()},location:{search:""},URLSearchParams,
  crypto:{randomUUID:()=> "11111111-2222-4333-8444-555555555555"},
  Option:function(label,id){this.value=String(id);this.label=label;},
  sessionStorage:{getItem:k=>storage.get(k)||null,setItem:(k,v)=>{if(failStorage)throw Error();storage.set(k,v);},removeItem:k=>storage.delete(k)},
  fetch:async(url,opts)=>{
   const verb=opts?.method??"GET";calls.push({url,verb,headers:opts?.headers,body:opts?.body});
   const next=routes.shift();
   assert.equal(verb,next?.[0]);
   if(next[1] instanceof Error)throw next[1];
   return {ok:next[1]<300,status:next[1],json:async()=>next[2]};
  }
 });
 const ready=vm.runInContext(script,api);
 return {ready, get, calls, submit:()=>get("form").onsubmit({preventDefault(){}}),retry:()=>get("retry").onclick(),
  refresh:()=>get("refresh").onclick(),status:()=>get("notice").textContent};
}
(async()=>{
 const store=new Map(), before=fakePage(store,[["GET",200,dto()],["POST",new Error("response dropped after commit")]]);
 await before.ready; await before.submit();
 assert.equal(store.size,1);
 assert.equal(before.get("ship").disabled,true);
 const request=before.calls[1].body;
 const after=fakePage(store,[["GET",200,dto("run-a",3)],["POST",200,{result:"already_shipped",reference:"O2CUI-41"}],["GET",503,{}],["GET",200,dto("run-a",3)]]);
 await after.ready;
 assert.equal(after.get("ship").disabled,true);assert.equal(after.get("retry").disabled,false);
 await after.submit();assert.equal(after.calls.length,1);
 await after.retry();
 assert.equal(after.calls[1].body,request);
 assert.equal(after.calls[1].headers["X-ERP-Demo-Run"],"run-a");
 assert.equal(store.size,0);
 assert.match(after.status(),/O2CUI-41.*Stok görünümü güncellenemedi/);
 assert.equal(after.get("retry").disabled,true);assert.equal(after.get("ship").disabled,true);
 await after.refresh();assert.match(after.status(),/O2CUI-41/);
 assert.doesNotMatch(after.status(),/güncellenemedi/);assert.equal(after.get("ship").disabled,false);
 console.log("PASS: reload preserves exact pending request; confirmed replay stays visible despite failed stock refresh");
 const liveStore=new Map(), posted=fakePage(liveStore,[["GET",200,dto()],["POST",200,{result:"shipped",reference:"O2CUI-42"}],["GET",new Error("stock unavailable")]]);
 await posted.ready;await posted.submit();
 assert.match(posted.status(),/Sevkiyat kaydedildi.*O2CUI-42.*Stok görünümü güncellenemedi/);
 assert.equal(posted.get("ship").disabled,true);assert.equal(liveStore.size,0);
 console.log("PASS: first confirmed shipment is not mislabeled or retried after GET failure");
 const oldStore=new Map(), old=fakePage(oldStore,[["GET",200,dto()],["POST",new Error("lost response")]]);
 await old.ready;await old.submit();
 const restarted=fakePage(oldStore,[["GET",200,dto("run-b")]]);
 await restarted.ready;
 assert.match(restarted.status(),/yeniden kuruldu/);assert.equal(oldStore.size,0);
 assert.equal(restarted.get("retry").disabled,true);assert.equal(restarted.calls.length,1);
 const race=fakePage(new Map(),[["GET",200,dto()],["POST",409,{result:"stale_demo"}],["GET",200,dto("run-b")]]);
 await race.ready;await race.submit();
 assert.match(race.status(),/yeniden kuruldu/);assert.equal(race.get("retry").disabled,true);
 const blocked=fakePage(new Map(),[["GET",200,dto()]],{failStorage:true});
 await blocked.ready;await blocked.submit();
 assert.equal(blocked.calls.length,1);assert.equal(blocked.get("ship").disabled,true);
 console.log("PASS: an old demo request is not replayed after restart; storage failure blocks the POST");
})().catch(err=>{console.error(err);process.exitCode=1;});
