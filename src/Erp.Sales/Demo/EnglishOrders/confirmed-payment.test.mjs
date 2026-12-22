import test from 'node:test';
import assert from 'node:assert/strict';
import { rememberConfirmedPayment, restoreConfirmedPayment } from './confirmed-payment.js';
import { paymentDetailRoute, financeHistoryRoute, salesRoute } from './routes.js';
const a={ userId:7, userName:'not-stored', token:'not-stored' };
const c='126d23d8-d128-4cf8-8c37-5c06ceb4303f';
const c2='7751bc77-70bc-4f31-bf34-75a7da302102';
function storage() { const o={}; return {o,getItem:k=>o[k]??null,setItem:(k,v)=>{o[k]=v}}; }
test('confirmed payment stores only actor/binding/resource IDs, not payment contents or pending write',()=>{
 const s=storage();
 assert.equal(rememberConfirmedPayment(s,a,c,17,19,23),true);
 const expected={userId:7,context:c,orderId:17,invoiceId:19,paymentId:23};
 assert.deepEqual(Object.values(s.o).map(JSON.parse),[expected]);
 assert.deepEqual(restoreConfirmedPayment(s,a,c),expected);
 assert.equal(restoreConfirmedPayment(s,{userId:8},c),null);
 assert.equal(restoreConfirmedPayment(s,a,c2),null);
 assert.equal(restoreConfirmedPayment(s,a,null),null);
});
test('invalid session storage and malformed recovery references fail closed',()=>{
 const s=storage();
 assert.equal(rememberConfirmedPayment(s,a,c,17,19,0),false);
 assert.equal(restoreConfirmedPayment(s,a,c),null);
 assert.equal(rememberConfirmedPayment(null,a,c,17,19,23),false);
 assert.equal(restoreConfirmedPayment(null,a,c),null);
 assert.equal(rememberConfirmedPayment(s,a,c,17,19,23),true);
 s.o[Object.keys(s.o)[0]]='bad json';
 assert.equal(restoreConfirmedPayment(s,a,c),null);
});
test('exact payment detail path is a bounded GET, not a payment write or history route',()=>{
 const path='/api/sales-orders/17/invoices/19/payments/23';
 assert.equal(paymentDetailRoute('GET',path),true);
 assert.equal(paymentDetailRoute('POST',path),false);
 assert.equal(salesRoute('POST',path),null);
 assert.equal(financeHistoryRoute('GET',path),false);
 assert.equal(paymentDetailRoute('GET',path+'/other'),false);
 assert.equal(paymentDetailRoute('GET',path.replace('23','2147483648')),false);
});
