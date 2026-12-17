import createClient, { type Middleware } from 'openapi-fetch';
import { apiLanguage } from '../i18n';
import type { paths } from './generated/schema';
import { ApiError, noAnswer, toProblem } from './problems';
import { sessionStore } from './session-store';

/** How long to wait for an answer before treating it as "no clear answer". */
export const answerTimeoutMs = 20_000;

const signInAndLanguage: Middleware = {
  onRequest({ request }) {
    request.headers.set('Accept-Language', apiLanguage());
    const token = sessionStore.token();
    if (token && !request.headers.has('Authorization')) {
      request.headers.set('Authorization', `Bearer ${token}`);
    }
    return request;
  },
  onResponse({ request, response }) {
    // Only a refusal of the current sign-in ends the session: a late 401 for a request the previous user sent must
    // not sign out whoever has signed in since.
    const sent = request.headers.get('Authorization');
    const token = sessionStore.token();
    if (response.status === 401 && sent && (token === null || sent === `Bearer ${token}`)) {
      sessionStore.end();
    }
    return response;
  },
};

/**
 * The API, typed from its OpenAPI document (`npm run api:types`). Every request carries the sign-in and the language.
 * Read with `read()`; save with `useSave()`, which adds the Idempotency-Key and the retry rules.
 */
export const api = createClient<paths>({
  baseUrl: globalThis.location?.origin ?? '',
  // Looked up on every call, so tests can stub fetch.
  fetch: (request) => globalThis.fetch(request),
});
api.use(signInAndLanguage);

/** An AbortSignal that fires after the answer timeout, or when `signal` does. Call `done()` when the answer came. */
export function withTimeout(signal?: AbortSignal): { signal: AbortSignal; done: () => void } {
  const controller = new AbortController();
  const abort = () => controller.abort();
  const timer = setTimeout(abort, answerTimeoutMs);
  signal?.addEventListener('abort', abort, { once: true });
  if (signal?.aborted) abort();
  return {
    signal: controller.signal,
    done: () => {
      clearTimeout(timer);
      signal?.removeEventListener('abort', abort);
    },
  };
}

interface Answer<T> {
  data?: T;
  error?: unknown;
  response: Response;
}

/**
 * Runs a read and returns its data, or throws an ApiError (a query's error). Pass TanStack Query's signal, so an
 * answer for an earlier filter is dropped:
 *
 *   queryFn: ({ signal }) => read((signal) => api.GET('/api/work-centers', { params: { query }, signal }), signal)
 */
export async function read<T>(call: (signal: AbortSignal) => Promise<Answer<T>>, signal?: AbortSignal): Promise<T> {
  const timeout = withTimeout(signal);
  try {
    const { data, error, response } = await call(timeout.signal);
    if (!response.ok) throw new ApiError(toProblem(response.status, error));
    return data as T;
  } catch (error) {
    if (error instanceof ApiError) throw error;
    throw new ApiError(noAnswer);
  } finally {
    timeout.done();
  }
}
