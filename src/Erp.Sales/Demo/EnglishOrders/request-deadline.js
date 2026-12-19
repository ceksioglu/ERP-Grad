export const requestTimeoutMillis = 15_000;

// Keep a browser-side deadline even if the local proxy is not responding.
// Do not turn a timeout into logout or classify a timed-out write as rejected.
export async function withRequestDeadline(run, parentSignal, ms = requestTimeoutMillis) {
  const deadline = new AbortController();
  const signal = parentSignal ? AbortSignal.any([parentSignal, deadline.signal]) : deadline.signal;
  const timer = setTimeout(() => deadline.abort(), ms);
  try {
    return await run(signal);
  } catch (error) {
    if (deadline.signal.aborted && !parentSignal?.aborted) {
      const timeout = new Error('The ERP request timed out. Check the connection and try again.');
      timeout.code = 'request_timeout';
      throw timeout;
    }
    throw error;
  } finally {
    clearTimeout(timer);
  }
}
