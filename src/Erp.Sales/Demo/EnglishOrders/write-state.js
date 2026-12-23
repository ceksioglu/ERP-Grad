// Each submission has its own identity. Session reset retires its promise without
// letting the old promise's completion alter a newer session or submission.
export function createWriteFlight() {
  let active = null;
  return {
    begin() {
      if (active !== null) return null;
      active = Symbol('submission');
      return active;
    },
    owns(id) { return id !== null && active === id; },
    busy() { return active !== null; },
    reset() { active = null; },
    finish(id) {
      if (id === null || active !== id) return false;
      active = null;
      return true;
    },
  };
}

// Persist ambiguity before sending, so logout or reload during the request
// cannot silently discard its identity. Missing flags from older builds are unknown.
export function preparePendingAttempt(pending) {
  return {
    hadUncertainOutcome: pending.uncertain !== false,
    saved: { ...pending, uncertain: true },
  };
}

// Once an earlier outcome is unknown, a later rejection cannot prove whether
// that earlier request committed. Only a successful initial/replay response
// reconciles it. A freshly dispatched known 4xx can still be corrected normally.
export function retainPending(hadUncertainOutcome, status, code) {
  return hadUncertainOutcome || !Number.isInteger(status) || status === 401 || status === 408
    || status === 429 || status >= 500 || code === 'idempotency_key_conflict';
}


// Recovery-only legacy UI: never authorize a new attempt or a replacement connection.
// The caller separately verifies the recognized legacy route and the account's write role.
export function canRecoverLegacyPending(pending, userId, employeeId, context) {
  return !!pending && pending.uncertain === true
    && userId != null && pending.userId === userId && !!context && pending.context === context
    && (pending.actorEmployeeId == null || pending.actorEmployeeId === employeeId);
}
