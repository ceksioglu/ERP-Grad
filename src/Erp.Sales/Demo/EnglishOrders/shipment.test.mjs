import assert from 'node:assert/strict';
import { createServer } from 'node:http';
import { once } from 'node:events';
import { test } from 'node:test';
import { canCompleteShipment, canReassignShipment, matchesShipmentWrite, rememberShipment, restoreShipment, verifiedShipment } from './shipment.js';
import { employeeLookupRoute, shipmentDocumentReadRoute, salesRoute } from './routes.js';
import { makeServer } from './server.mjs';

const prepared = {
  documentId:3, shipmentNumber:'SHP-00000003', orderId:7, orderLineId:5, locationId:2, preparedQuantity:2,
  createdBy:4, responsibleEmployeeId:8, shipmentId:null, actualQuantity:null, completedBy:null, completedOn:null,
};
const done = {...prepared, shipmentId:9, actualQuantity:1, completedBy:8, completedOn:'2026-12-16'};
test('a shipment reads only as its exact order and document, with an internally consistent number and status', () => {
  assert.equal(verifiedShipment(prepared,7,3),prepared);
  assert.equal(verifiedShipment(done,7,3),done);
  assert.equal(verifiedShipment(prepared,9,3),null);
  assert.equal(verifiedShipment({...prepared,shipmentNumber:'SHP-99999999'},7,3),null);
  assert.equal(verifiedShipment({...done,completedBy:4},7,3),null);
  assert.equal(verifiedShipment({...done,actualQuantity:3},7,3),null);
});
test('preview action gates distinguish creator, responsible employee and administrator', () => {
  assert.equal(canCompleteShipment(prepared,4),false);
  assert.equal(canCompleteShipment(prepared,8),true);
  assert.equal(canCompleteShipment(done,8),false);
  assert.equal(canReassignShipment(prepared,4,false),true);
  assert.equal(canReassignShipment(prepared,9,true),true);
  assert.equal(canReassignShipment(prepared,8,false),false);
  assert.equal(canReassignShipment(done,4,true),false);
});
test('response must match the current actor, action and immutable document', () => {
  const prepare={type:'prepare-shipment',orderId:7,path:'/api/sales-orders/7/shipment-documents',actorEmployeeId:4,
    body:JSON.stringify({orderLineId:5,locationId:2,quantity:2,responsibleEmployeeId:8})};
  assert.equal(matchesShipmentWrite(prepare,prepared),true);
  assert.equal(matchesShipmentWrite(prepare,{...prepared,createdBy:8}),false);
  const complete={...prepare,type:'complete-shipment',actorEmployeeId:8,path:prepare.path+'/3/completion',
    body:JSON.stringify({quantity:1,shippedOn:'2026-12-16'})};
  assert.equal(matchesShipmentWrite(complete,done),true);
  assert.equal(matchesShipmentWrite(complete,prepared),false);
  assert.equal(matchesShipmentWrite({...complete,path:prepare.path+'/4/completion'},done),false);
});
test('saved references contain only IDs, and reopen on the same account, lease and order', () => {
  const map=new Map(), storage={setItem:(k,v)=>map.set(k,v),getItem:k=>map.get(k)};
  const context=crypto.randomUUID();
  rememberShipment(storage,4,context,7,3);
  assert.equal(restoreShipment(storage,4,context,7),3);
  assert.equal(restoreShipment(storage,8,context,7),null);
  assert.equal(restoreShipment(storage,4,crypto.randomUUID(),7),null);
  assert.equal(restoreShipment(storage,4,context,9),null);
});
test('only exact document IDs, keyed document mutations and active employee lookup are allowlisted', () => {
  assert.equal(salesRoute('POST','/api/sales-orders/7/shipments'),null);
  assert.equal(shipmentDocumentReadRoute('GET','/api/sales-orders/7/shipment-documents/3'),true);
  assert.equal(shipmentDocumentReadRoute('GET','/api/sales-orders/7/shipment-documents'),false);
  assert.equal(shipmentDocumentReadRoute('GET','/api/sales-orders/7/shipment-documents/2147483648'),false);
  const url=query=>new URL('http://127.0.0.1/api/employees?'+query);
  assert.equal(employeeLookupRoute('GET',url('pageSize=12&search=Sam')),true);
  assert.equal(employeeLookupRoute('GET',url('pageSize=12&includeInactive=true')),false);
  assert.equal(employeeLookupRoute('GET',url('pageSize=12&pageSize=12')),false);
});
test('preview proxy forwards only the active employee search and strips contact data', async t => {
  async function listen(srv) {
    srv.listen(0,'127.0.0.1');
    await once(srv,'listening');
    return srv.address().port;
  }
  const seen=[];
  const api=createServer((req,res)=>{
    seen.push(req.url);
    res.writeHead(200,{'Content-Type':'application/json'});
    res.end(JSON.stringify({total:1,items:[{employeeId:8,employeeNo:'E-8',firstName:'Sam',lastName:'Sample',
      isActive:true,email:'not-needed@example.test',phone:'000'}]}));
  });
  const apiPort=await listen(api); t.after(()=>api.close());
  const proxy=makeServer({apiPort});
  const base='http://127.0.0.1:'+await listen(proxy); t.after(()=>proxy.close());
  const res=await fetch(base+'/api/employees?pageSize=12&search=Sam');
  assert.equal(res.status,200);
  assert.deepEqual(await res.json(),{total:1,items:[{employeeId:8,employeeNo:'E-8',firstName:'Sam',lastName:'Sample',isActive:true}]});
  assert.equal((await fetch(base+'/api/users')).status,404);
  assert.equal((await fetch(base+'/api/employees?pageSize=12&includeInactive=true')).status,404);
  assert.deepEqual(seen,['/api/employees?pageSize=12&search=Sam']);
});
