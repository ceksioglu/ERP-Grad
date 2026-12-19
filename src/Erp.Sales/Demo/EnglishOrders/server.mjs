import { createServer } from 'node:http';
import { readFile } from 'node:fs/promises';
import { pathToFileURL } from 'node:url';
import { employeeLookupRoute, financeHistoryRoute, invoiceDetailRoute, paymentDetailRoute, salesRoute, shipmentDocumentReadRoute, validKey } from './routes.js';
import { createWriteUpstream } from './write-upstream.mjs';
import { validPagingQuery } from './model.js';

const assets = new Map([
  ['/', ['index.html', 'text/html; charset=utf-8']],
  ['/request-deadline.js', ['request-deadline.js', 'text/javascript; charset=utf-8']],
  ['/app.js', ['app.js', 'text/javascript; charset=utf-8']],
  ['/styles.css', ['styles.css', 'text/css; charset=utf-8']],
  ['/shipment.js', ['shipment.js', 'text/javascript; charset=utf-8']],
  ['/shipment-view.js', ['shipment-view.js', 'text/javascript; charset=utf-8']],
  ['/confirmed-payment.js', ['confirmed-payment.js', 'text/javascript; charset=utf-8']],
  ['/model.js', ['model.js', 'text/javascript; charset=utf-8']],
  ['/routes.js', ['routes.js', 'text/javascript; charset=utf-8']],
  ['/workflow.js', ['workflow.js', 'text/javascript; charset=utf-8']],
  ['/write-state.js', ['write-state.js', 'text/javascript; charset=utf-8']],
  ['/finance/model.js', ['finance/model.js', 'text/javascript; charset=utf-8']],
  ['/finance/view.js', ['finance/view.js', 'text/javascript; charset=utf-8']],
]);
const limits = { loginBytes: 16_384, requestMillis: 12_000 };

function port(value, fallback) {
  const num = value ? Number(value) : fallback;
  if (!Number.isInteger(num) || num < 1 || num > 65535) throw new Error('Port must be an integer from 1 through 65535.');
  return num;
}

export function makeServer({ apiPort = 5085, keepAliveMillis = 0, requestMillis = limits.requestMillis } = {}) {
  const upstreamWrites = createWriteUpstream(apiPort, requestMillis, keepAliveMillis);
  const server = createServer(async (req, res) => {
    res.setHeader('X-Content-Type-Options', 'nosniff');
    res.setHeader('Referrer-Policy', 'no-referrer');
    res.setHeader('Cache-Control', 'no-store');
    res.setHeader('Content-Security-Policy', "default-src 'self'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'; object-src 'none'");
    const writeJson = (status, code) => {
      res.writeHead(status, { 'Content-Type': 'application/problem+json; charset=utf-8' });
      res.end(JSON.stringify({ status, code }));
    };

    try {
      const hosts = ['127.0.0.1', 'localhost'].map(host => `${host}:${req.socket.localPort}`);
      if (!hosts.includes(req.headers.host)) {
        return writeJson(403, 'foreign_origin');
      }
      const url = new URL(req.url, 'http://127.0.0.1');
      if (!req.url.startsWith('/') || url.origin !== 'http://127.0.0.1') {
        return writeJson(400, 'invalid_request');
      }

      if (url.pathname.startsWith('/api/') && (req.headers['sec-fetch-site'] === 'cross-site'
          || (req.headers.origin && !hosts.some(host => `http://${host}` === req.headers.origin)))) {
        return writeJson(403, 'foreign_origin');
      }
      if (url.pathname === '/api/ui-write-context' && req.method === 'GET' && !url.search) {
        try {
          const id = await upstreamWrites.lease();
          res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8' });
          return res.end(JSON.stringify({ id }));
        } catch {
          return writeJson(502, 'api_unavailable');
        }
      }
      const login = url.pathname === '/api/auth/login' && req.method === 'POST' && !url.search;
      const list = url.pathname === '/api/sales-orders' && req.method === 'GET';
      const detail = /^\/api\/sales-orders\/[1-9]\d*$/.test(url.pathname) && req.method === 'GET' && !url.search;
      const invoice = !url.search && invoiceDetailRoute(req.method, url.pathname);
      const paymentDetail = !url.search && paymentDetailRoute(req.method, url.pathname);
      const financeHistory = financeHistoryRoute(req.method, url.pathname);
      const profile = url.pathname === '/api/auth/me' && req.method === 'GET' && !url.search;
      const shipmentDoc = !url.search && shipmentDocumentReadRoute(req.method, url.pathname);
      const employees = employeeLookupRoute(req.method, url);
      const write = !url.search && salesRoute(req.method, url.pathname);
      if (login || list || detail || invoice || financeHistory || paymentDetail || profile || shipmentDoc || employees || write) {
        if ((list || financeHistory) && !validPagingQuery(url.searchParams)) return writeJson(400, 'invalid_query');
        const headers = { 'Accept': 'application/json', 'Accept-Language': 'en-US' };
        if (!login && req.headers.authorization) headers.Authorization = req.headers.authorization;
        if (write) {
          if (!validKey(req.headers['idempotency-key'])) return writeJson(400, 'idempotency_key_invalid');
          if (!validKey(req.headers['x-erp-write-context'])) return writeJson(409, 'write_context_changed');
          headers['Idempotency-Key'] = req.headers['idempotency-key'];
        }
        // Finance confirms its selected order and invoice on the same API
        // connection that will receive its write. Ordinary reads need no lease.
        const leasedRead = paymentDetail || ((detail || invoice || financeHistory || shipmentDoc || employees) && req.headers['x-erp-write-context'] !== undefined);
        if (leasedRead && !validKey(req.headers['x-erp-write-context'])) return writeJson(409, 'write_context_changed');
        const employeeBody = raw => {
          const page = JSON.parse(raw);
          if (!Array.isArray(page?.items)) throw new Error('Invalid directory response');
          return JSON.stringify({ items: page.items.map(({employeeId, employeeNo, firstName, lastName, isActive}) =>
            ({employeeId, employeeNo, firstName, lastName, isActive})), total: page.total });
        };
        let body;
        if (login || (write && req.method !== 'DELETE')) {
          if (!/^application\/json(?:;|$)/i.test(req.headers['content-type'] ?? '')) {
            return writeJson(415, 'invalid_content_type');
          }
          const buffers = [];
          let length = 0;
          for await (const chunk of req) {
            length += chunk.length;
            if (length > limits.loginBytes) return writeJson(413, 'request_too_large');
            buffers.push(chunk);
          }
          body = Buffer.concat(buffers);
          headers['Content-Type'] = 'application/json';
        }
        try {
          if (write || leasedRead) {
            const result = await upstreamWrites.mutate(req.method, url.pathname + url.search, headers, body, req.headers['x-erp-write-context']);
            const contentType = result.headers['content-type'] ?? '';
            if (!/^application\/(?:problem\+)?json\b/i.test(contentType)) {
              return writeJson(result.status >= 400 ? result.status : 502, 'unexpected_response');
            }
            if (result.headers['idempotent-replayed'] === 'true') res.setHeader('Idempotent-Replayed', 'true');
            const payload = employees && result.status < 400 ? employeeBody(result.data) : result.data;
            res.writeHead(result.status, { 'Content-Type': contentType });
            return res.end(payload);
          }
          const upstream = await fetch(`http://127.0.0.1:${apiPort}${url.pathname}${url.search}`, {
            method: req.method, headers, body, redirect: 'error', signal: AbortSignal.timeout(requestMillis),
          });
          const contentType = upstream.headers.get('content-type') ?? '';
          if (!/^application\/(?:problem\+)?json\b/i.test(contentType)) {
            return writeJson(upstream.ok ? 502 : upstream.status, 'unexpected_response');
          }
          const data = await upstream.arrayBuffer();
          const payload = employees && upstream.ok ? employeeBody(Buffer.from(data)) : Buffer.from(data);
          res.writeHead(upstream.status, { 'Content-Type': contentType });
          return res.end(payload);
        } catch (error) {
          if (error.code === 'write_context_changed') return writeJson(409, 'write_context_changed');
          return writeJson(502, 'api_unavailable');
        }
      }

      const asset = assets.get(url.pathname);
      if (!asset || req.method !== 'GET') return writeJson(404, 'not_found');
      const data = await readFile(new URL(asset[0], import.meta.url));
      res.writeHead(200, { 'Content-Type': asset[1] });
      return res.end(data);
    } catch {
      if (!res.headersSent) return writeJson(500, 'ui_error');
      res.end();
    }
  });
  server.once('close', () => upstreamWrites.close());
  return server;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const apiPort = port(process.env.ERP_API_PORT, 5085);
  const uiPort = port(process.env.ERP_UI_PORT, 5095);
  if (apiPort === uiPort) throw new Error('ERP_API_PORT and ERP_UI_PORT must differ.');
  const server = makeServer({ apiPort, keepAliveMillis: 15_000 });
  server.listen(uiPort, '127.0.0.1', () => {
    console.log(`O2C UI: http://127.0.0.1:${uiPort} (API: 127.0.0.1:${apiPort})`);
  });
}
