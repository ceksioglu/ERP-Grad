import { QueryClientProvider } from '@tanstack/react-query';
import { act, renderHook, waitFor } from '@testing-library/react';
import type { ReactNode } from 'react';
import { describe, expect, it } from 'vitest';
import { fakeApi, json, problem } from '@/test/fake-api';
import { testQueryClient, testUser } from '@/test/render';
import { Roles } from '../roles';
import { api } from './client';
import { pendingSaves } from './pending';
import { useSession } from './session';
import { sessionStore } from './session-store';
import { SessionProvider } from './SessionProvider';

const production = testUser([Roles.Production], 7);
const later = () => new Date(Date.now() + 3_600_000).toISOString();

function renderSession() {
  const queryClient = testQueryClient();
  const wrapper = ({ children }: { children: ReactNode }) => (
    <QueryClientProvider client={queryClient}>
      <SessionProvider>{children}</SessionProvider>
    </QueryClientProvider>
  );
  return { ...renderHook(() => useSession(), { wrapper }), queryClient };
}

describe('the session', () => {
  it('signs in and loads the account; the password is sent once and kept nowhere', async () => {
    const server = fakeApi({
      'POST /api/auth/login': () => json(200, { accessToken: 'abc', tokenType: 'Bearer', expiresAt: later() }),
      'GET /api/auth/me': () => json(200, production),
    });
    const { result } = renderSession();

    let refused: unknown;
    await act(async () => {
      refused = await result.current.signIn('production', 'secret-password');
    });

    expect(refused).toBeNull();
    expect(result.current.status).toBe('signedIn');
    expect(result.current.user).toEqual(production);
    expect(server.to('GET', '/api/auth/me')[0]!.headers.get('Authorization')).toBe('Bearer abc');
    expect(JSON.stringify({ ...sessionStorage, ...localStorage })).not.toContain('secret-password');
  });

  it("shows the API's refusal of a wrong password", async () => {
    fakeApi({ 'POST /api/auth/login': () => problem(401, 'invalid_credentials', 'Wrong user name or password.') });
    const { result } = renderSession();

    let refused: unknown;
    await act(async () => {
      refused = await result.current.signIn('production', 'wrong');
    });

    expect(refused).toMatchObject({ code: 'invalid_credentials', title: 'Wrong user name or password.' });
    expect(result.current.status).toBe('signedOut');
  });

  it('checks a token kept from before the reload', async () => {
    sessionStore.save({ accessToken: 'kept', expiresAt: later() });
    fakeApi({ 'GET /api/auth/me': () => json(200, production) });

    const { result } = renderSession();

    expect(result.current.status).toBe('checking');
    await waitFor(() => expect(result.current.status).toBe('signedIn'));
  });

  it('ends when the API refuses the token, and forgets every cached answer', async () => {
    sessionStore.save({ accessToken: 'kept', expiresAt: later() });
    fakeApi({
      'GET /api/auth/me': () => json(200, production),
      'GET /api/departments': () => problem(401, 'unauthorized', 'Sign in.'),
    });
    const { result, queryClient } = renderSession();
    await waitFor(() => expect(result.current.status).toBe('signedIn'));
    queryClient.setQueryData(['private'], 'the last user saw this');

    await act(async () => {
      await api.GET('/api/departments');
    });

    expect(result.current.status).toBe('signedOut');
    expect(result.current.reason).toBe('expired');
    expect(queryClient.getQueryData(['private'])).toBeUndefined();
    expect(sessionStore.read()).toBeNull();
  });

  it("keeps another user's pending saves, for them, when someone else signs in and out", async () => {
    const pending = { key: 'k', request: { method: 'post' as const, path: '/api/x' }, startedAt: '' };
    pendingSaves.write(7, 'a', pending);
    pendingSaves.write(8, 'b', pending);
    fakeApi({
      'POST /api/auth/login': () => json(200, { accessToken: 'abc', tokenType: 'Bearer', expiresAt: later() }),
      'GET /api/auth/me': () => json(200, production),
    });
    const { result } = renderSession();

    await act(async () => {
      await result.current.signIn('production', 'secret');
    });
    act(() => result.current.signOut());

    expect(pendingSaves.read(7, 'a')).toEqual(pending);
    expect(pendingSaves.read(8, 'b')).toEqual(pending);
  });

  it('says when the API could not be reached, and checks again on request', async () => {
    sessionStore.save({ accessToken: 'kept', expiresAt: later() });
    fakeApi({ 'GET /api/auth/me': ['no answer', json(200, production)] });
    const { result } = renderSession();
    await waitFor(() => expect(result.current.status).toBe('unreachable'));

    act(() => result.current.recheck());

    await waitFor(() => expect(result.current.status).toBe('signedIn'));
  });
});
