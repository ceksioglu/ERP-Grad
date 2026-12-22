import { Agent, request } from 'node:http';
import { randomUUID } from 'node:crypto';

// The opaque write lease belongs to the exact TCP connection that supplied it.
// A replacement socket is rejected before request headers or body are sent.
export function createWriteUpstream(apiPort, requestMillis, keepAliveMillis = 0) {
  const agent = new Agent({ keepAlive: true, maxSockets: 1, maxFreeSockets: 1 });
  const ids = new WeakMap();
  let activeLease = null;
  let exchanges = 0;
  const keepAlive = keepAliveMillis > 0 ? setInterval(() => {
    const lease = activeLease;
    if (!lease || exchanges !== 0) return;
    // Keep only an already verified socket active. A replacement is rejected
    // by exchange before any byte is sent, without authorizing an old write.
    void exchange("GET", "/api/system", { Accept: "application/json" }, undefined, lease, false)
      .catch(() => { if (activeLease === lease) activeLease = null; });
  }, keepAliveMillis) : null;
  keepAlive?.unref();
  function exchange(method, path, headers, body, lease, probe) {
    exchanges++;
    return new Promise((resolve, reject) => {
      let socket;
      const outbound = request({
        host: '127.0.0.1', port: apiPort, method, path, headers, agent,
        signal: AbortSignal.timeout(requestMillis),
      });
      outbound.once('error', reject);
      outbound.once('socket', assigned => {
        socket = assigned;
        if (!probe && ids.get(socket) !== lease) {
          const change = new Error('write_context_changed');
          change.code = 'write_context_changed';
          outbound.destroy(change);
          return;
        }
        outbound.end(body);
      });
      outbound.once('response', incoming => {
        const chunks = [];
        incoming.on('data', chunk => chunks.push(chunk));
        incoming.once('error', reject);
        incoming.once('end', () => resolve({
          socket, status: incoming.statusCode, headers: incoming.headers, data: Buffer.concat(chunks),
        }));
      });
    }).finally(() => { exchanges--; });
  }
  return {
    async lease() {
      const info = await exchange('GET', '/api/system', { Accept: 'application/json' }, undefined, undefined, true);
      if (info.status !== 200 || !/^application\/json\b/i.test(info.headers['content-type'] ?? '')) throw new Error('api_unavailable');
      if (!ids.has(info.socket)) ids.set(info.socket, randomUUID());
      activeLease = ids.get(info.socket);
      return activeLease;
    },
    mutate(method, path, headers, body, lease) {
      if (body !== undefined) headers['Content-Length'] = body.length;
      return exchange(method, path, headers, body, lease, false);
    },
    close() { clearInterval(keepAlive); activeLease = null; agent.destroy(); },
  };
}
