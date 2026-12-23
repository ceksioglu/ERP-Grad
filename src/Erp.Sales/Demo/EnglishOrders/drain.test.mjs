import { test } from 'node:test';
import assert from 'node:assert/strict';
import { canRecoverLegacyPending } from './write-state.js';

const original = { userId: 8, actorEmployeeId: 17, context: 'legacy-lease', uncertain: true };

test('only a previously submitted operation on the same legacy account, actor and lease is recoverable', () => {
  assert.equal(canRecoverLegacyPending(original, 8, 17, 'legacy-lease'), true);
  assert.equal(canRecoverLegacyPending(null, 8, 17, 'legacy-lease'), false);
  assert.equal(canRecoverLegacyPending({ ...original, uncertain: false }, 8, 17, 'legacy-lease'), false);
  assert.equal(canRecoverLegacyPending({ ...original, uncertain: undefined }, 8, 17, 'legacy-lease'), false);
  assert.equal(canRecoverLegacyPending(original, 9, 17, 'legacy-lease'), false);
  assert.equal(canRecoverLegacyPending(original, 8, 19, 'legacy-lease'), false);
  assert.equal(canRecoverLegacyPending(original, 8, 17, 'replacement-lease'), false);
  assert.equal(canRecoverLegacyPending(original, 8, 17, null), false);
});
