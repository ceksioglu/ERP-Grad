import { vi } from 'vitest';

/** A request the screen sent. */
export interface Call {
  method: string;
  path: string;
  query: URLSearchParams;
  headers: Headers;
  body: unknown;
}

/** What a fake route answers: a response, or 'no answer' for a request that never arrives. */
export type Reply = Response | 'no answer' | 'never';

export function json(status: number, body?: unknown): Response {
  return body === undefined
    ? new Response(null, { status })
    : new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
}

/** An API error, as the API sends it. */
export function problem(status: number, code: string, title: string, errors?: Record<string, string[]>): Response {
  return new Response(JSON.stringify({ status, code, title, errors }), {
    status,
    headers: { 'Content-Type': 'application/problem+json' },
  });
}

/** One page of a list. */
export function page<T>(items: T[], total = items.length, pageNumber = 1, pageSize = 50) {
  return { items, page: pageNumber, pageSize, total };
}

/** One page of these rows, as the API would answer this call: for a list longer than a page. */
export function pageOf<T>(rows: T[], { query }: Call) {
  const number = Number(query.get('page') ?? 1);
  const size = Math.min(Number(query.get('pageSize') ?? 50), 200);
  return page(rows.slice((number - 1) * size, number * size), rows.length, number, size);
}

/**
 * Replaces fetch with fake routes, "METHOD /api/path/{id}", and records every request. A route can be a list of
 * replies, used one after another (the last one repeats). Unknown routes answer 404.
 *
 *   const api = fakeApi({ 'GET /api/work-centers': () => json(200, page([...])) });
 */
export function fakeApi(routes: Record<string, ((call: Call) => Reply | Promise<Reply>) | Reply[]>) {
  const calls: Call[] = [];
  const used = new Map<string, number>();
  const matchers = Object.entries(routes).map(([route, reply]) => {
    const [method, template] = route.split(' ') as [string, string];
    const pattern = new RegExp(`^${template.replace(/\{[^}]+\}/g, '[^/]+')}$`);
    return { route, method, pattern, reply };
  });

  const fetch = vi.fn(async (request: Request): Promise<Response> => {
    const url = new URL(request.url);
    const text = await request.clone().text();
    const call: Call = {
      method: request.method,
      path: url.pathname,
      query: url.searchParams,
      headers: request.headers,
      body: text ? JSON.parse(text) : undefined,
    };
    calls.push(call);
    const match = matchers.find((matcher) => matcher.method === call.method && matcher.pattern.test(call.path));
    if (!match) return problem(404, 'not_found', `No fake route for ${call.method} ${call.path}`);

    let reply: Reply;
    if (Array.isArray(match.reply)) {
      const index = used.get(match.route) ?? 0;
      used.set(match.route, index + 1);
      reply = match.reply[Math.min(index, match.reply.length - 1)]!;
    } else {
      reply = await match.reply(call);
    }
    if (reply === 'no answer') throw new TypeError('Failed to fetch');
    if (reply === 'never') {
      return new Promise<Response>((_, reject) =>
        request.signal.addEventListener('abort', () => reject(new DOMException('Aborted', 'AbortError'))),
      );
    }
    return reply.clone();
  });
  vi.stubGlobal('fetch', fetch);

  return {
    calls,
    writes: () => calls.filter((call) => call.method !== 'GET'),
    to: (method: string, path: string) => calls.filter((call) => call.method === method && call.path === path),
  };
}
