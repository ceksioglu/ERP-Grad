import assert from 'node:assert/strict';
import { test } from 'node:test';
import { createWriteFlight, preparePendingAttempt, retainPending } from './write-state.js';

test('a stale completion cannot unlock a newer session retry', async () => {
  const flight = createWriteFlight();
  const original = flight.begin();
  assert.equal(flight.begin(), null);
  let releaseOld;
  const oldFinally = new Promise(resolve => { releaseOld = resolve; }).then(() => flight.finish(original));
  flight.reset();
  const retry = flight.begin();
  assert.equal(flight.owns(original), false);
  assert.equal(flight.owns(retry), true);
  releaseOld();
  assert.equal(await oldFinally, false);
  assert.equal(flight.busy(), true);
  assert.equal(flight.begin(), null);
  assert.equal(flight.finish(retry), true);
  assert.equal(flight.busy(), false);
});

test('an uncertain result retains the exact key even if the next attempt is rejected before dispatch', () => {
  const key = crypto.randomUUID();
  const original = { key, body: '{"quantity":2}', uncertain: false };
  const first = preparePendingAttempt(original);
  assert.equal(retainPending(first.hadUncertainOutcome, 502, 'api_unavailable'), true);
  assert.equal(preparePendingAttempt({ key, body: original.body }).hadUncertainOutcome, true);
  const reopened = JSON.parse(JSON.stringify(first.saved));
  const retry = preparePendingAttempt(reopened);
  for (const status of [400, 401, 403, 404, 409, 502]) {
    assert.equal(retainPending(retry.hadUncertainOutcome, status, 'foreign_origin'), true);
  }
  assert.equal(retry.saved.key, key);
  assert.equal(retry.saved.body, original.body);
  assert.equal(retainPending(false, 403, 'foreign_origin'), false);
  assert.equal(retainPending(false, 400, 'invalid_content_type'), false);
});
