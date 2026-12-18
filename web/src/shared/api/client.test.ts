import { afterEach, describe, expect, it, vi } from 'vitest';
import { fakeApi, json, problem } from '@/test/fake-api';
import { api } from './client';
import { sessionStore } from './session-store';

const later = () => new Date(Date.now() + 3_600_000).toISOString();

describe('the client', () => {
  let stop = () => {};
  afterEach(() => stop());

  function watchEnd() {
    const ended = vi.fn();
    stop = sessionStore.onEnd(ended);
    return ended;
  }

  it('sends the current sign-in and the language with every request', async () => {
    sessionStore.save({ accessToken: 'current', expiresAt: later() });
    const server = fakeApi({ 'GET /api/departments': () => json(200, { items: [], page: 1, pageSize: 50, total: 0 }) });

    await api.GET('/api/departments');

    expect(server.calls[0]!.headers.get('Authorization')).toBe('Bearer current');
    expect(server.calls[0]!.headers.get('Accept-Language')).toBe('en-US');
  });

  it('ends the session when the API refuses the current sign-in', async () => {
    sessionStore.save({ accessToken: 'current', expiresAt: later() });
    fakeApi({ 'GET /api/departments': () => problem(401, 'unauthorized', 'Sign in.') });
    const ended = watchEnd();

    await api.GET('/api/departments');

    expect(ended).toHaveBeenCalledOnce();
  });

  it("does not sign out the new account when a late 401 answers the previous user's request", async () => {
    let answer!: (reply: Response) => void;
    fakeApi({ 'GET /api/departments': () => new Promise<Response>((resolve) => (answer = resolve)) });
    sessionStore.save({ accessToken: 'previous', expiresAt: later() });
    const late = api.GET('/api/departments'); // sent by the previous user
    sessionStore.save({ accessToken: 'next', expiresAt: later() }); // someone else signs in meanwhile
    const ended = watchEnd();

    await vi.waitFor(() => expect(answer).toBeTypeOf('function')); // the request has arrived
    answer(problem(401, 'unauthorized', 'Sign in.'));
    await late;

    expect(ended).not.toHaveBeenCalled();
  });
});
