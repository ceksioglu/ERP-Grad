import { useQuery } from '@tanstack/react-query';
import { act, renderHook, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { fakeApi, json, problem, type Reply } from '@/test/fake-api';
import { providers, signedIn, testUser } from '@/test/render';
import { Roles } from '../roles';
import { api, answerTimeoutMs, read } from './client';
import { saveRequest, useSave } from './saves';
import { sessionStore } from './session-store';

// The rules every save follows (docs/frontend-guide.md, section 6), tested once here for every screen.

const retire = saveRequest('post', '/api/work-centers/{id}/deactivate', { params: { path: { id: 4 } } });
const retired = { workCenterId: 4, workCenterCode: 'WC-1', isActive: false };
const path = '/api/work-centers/4/deactivate';

function renderSave(userId = 7) {
  const wrapper = providers(signedIn(testUser([Roles.Production], userId)));
  return renderHook(() => useSave({ id: 'test.retire' }), { wrapper });
}

async function saveWith(...replies: Reply[]) {
  const server = fakeApi({ [`POST ${path}`]: replies });
  const hook = renderSave();
  await act(() => hook.result.current.save(retire));
  return { server, hook };
}

afterEach(() => {
  vi.useRealTimers();
});

describe('every save', () => {
  it('sends a new Idempotency-Key, the sign-in and the language', async () => {
    const { server, hook } = await saveWith(json(200, retired));
    await act(() => hook.result.current.save(retire));

    const [first, second] = server.writes();
    expect(first!.headers.get('Idempotency-Key')).toMatch(
      /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/,
    );
    expect(second!.headers.get('Idempotency-Key')).not.toBe(first!.headers.get('Idempotency-Key'));
    expect(first!.headers.get('Authorization')).toBe('Bearer test-token');
    expect(first!.headers.get('Accept-Language')).toBe('en-US');
    expect(hook.result.current.status).toBe('saved');
  });

  it('sends no key, and keeps nothing in the browser, for a request with a password', async () => {
    const server = fakeApi({ 'POST /api/auth/password': ['no answer'] });
    const hook = renderSave();

    await act(() =>
      hook.result.current.save(
        saveRequest('post', '/api/auth/password', { body: { currentPassword: 'old', newPassword: 'new' } }),
      ),
    );

    expect(server.writes()[0]!.headers.has('Idempotency-Key')).toBe(false);
    expect(Object.keys(sessionStorage).filter((key) => key.startsWith('erp.pending.'))).toEqual([]);
  });

  it('adds the key to a write that requires one, which the screen sends without headers', async () => {
    // The API documents the key as a required header on these writes; a screen never passes it (typecheck checks).
    const approve = saveRequest('post', '/api/production-plans/{id}/approve', { params: { path: { id: 4 } } });
    // @ts-expect-error a path parameter the API doesn't have is still refused
    saveRequest('post', '/api/production-plans/{id}/approve', { params: { path: { planId: 4 } } });
    const server = fakeApi({ 'POST /api/production-plans/{id}/approve': () => json(200, { planId: 4 }) });
    const hook = renderSave();

    await act(() => hook.result.current.save(approve));

    expect(server.writes()[0]!.path).toBe('/api/production-plans/4/approve');
    expect(server.writes()[0]!.headers.get('Idempotency-Key')).toBeTruthy();
  });
});

describe('no clear answer: it may or may not be saved', () => {
  it.each<[string, Reply]>([
    ['no answer', 'no answer'],
    ['408', problem(408, 'timeout', 'Request timeout')],
    ['500', problem(500, 'internal_error', 'Server error')],
    ['503', json(503)],
    [
      'a success that cannot be read',
      new Response('{"workCenterId":', { status: 200, headers: { 'Content-Type': 'application/json' } }),
    ],
  ])('%s keeps the form locked with Retry', async (_, reply) => {
    const { hook } = await saveWith(reply);

    expect(hook.result.current.status).toBe('pending');
    expect(hook.result.current.locked).toBe(true);
    expect(hook.result.current.pending).toEqual(retire);
  });

  it('gives up waiting after 20 seconds', async () => {
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });
    fakeApi({ [`POST ${path}`]: ['never'] });
    const hook = renderSave();

    let saving!: Promise<void>;
    act(() => {
      saving = hook.result.current.save(retire);
    });
    expect(hook.result.current.status).toBe('saving');
    await act(async () => {
      await vi.advanceTimersByTimeAsync(answerTimeoutMs);
      await saving;
    });

    expect(hook.result.current.status).toBe('pending');
  });

  it('Retry sends the same request with the same key, so it is saved once', async () => {
    const { server, hook } = await saveWith('no answer', json(200, retired));

    await act(() => hook.result.current.retry());

    const [first, again] = server.writes();
    expect(again!.headers.get('Idempotency-Key')).toBe(first!.headers.get('Idempotency-Key'));
    expect(again!.path).toBe(first!.path);
    expect(again!.body).toEqual(first!.body);
    expect(hook.result.current.status).toBe('saved');
    expect(hook.result.current.locked).toBe(false);
  });

  it('survives a reload, and comes back with Retry for the same user only', async () => {
    const { hook } = await saveWith('no answer');
    hook.unmount();

    const sameUser = renderSave(7);
    expect(sameUser.result.current.status).toBe('pending');
    expect(sameUser.result.current.pending).toEqual(retire);

    const otherUser = renderSave(8);
    expect(otherUser.result.current.status).toBe('idle');
    expect(otherUser.result.current.pending).toBeNull();
  });

  it('waits for its own user while another account signs in and saves, then Retry sends the same key', async () => {
    const server = fakeApi({ [`POST ${path}`]: ['no answer', json(200, retired), json(200, retired)] });
    const first = renderSave(7);
    await act(() => first.result.current.save(retire));
    first.unmount(); // user 7 signs out, and user 8 signs in on the same tab

    const other = renderSave(8);
    expect(other.result.current.status).toBe('idle');
    await act(() => other.result.current.save(retire));
    expect(other.result.current.status).toBe('saved');
    other.unmount(); // user 8 signs out, and user 7 is back

    const back = renderSave(7);
    expect(back.result.current.status).toBe('pending');
    expect(back.result.current.pending).toEqual(retire);
    await act(() => back.result.current.retry());

    const [lost, others, again] = server.writes();
    expect(others!.headers.get('Idempotency-Key')).not.toBe(lost!.headers.get('Idempotency-Key'));
    expect(again!.headers.get('Idempotency-Key')).toBe(lost!.headers.get('Idempotency-Key'));
    expect(again!.body).toEqual(lost!.body);
    expect(back.result.current.status).toBe('saved');
  });

  it('stays for Retry when the session ends during the save', async () => {
    const ended = vi.fn();
    const stop = sessionStore.onEnd(ended);
    const { hook } = await saveWith(problem(401, 'unauthorized', 'Sign in'));
    stop();

    expect(ended).toHaveBeenCalled();
    expect(hook.result.current.status).toBe('pending');
    expect(renderSave(7).result.current.status).toBe('pending');
  });
});

describe('an answer after the form is gone', () => {
  it('runs nothing for the next user, and keeps nothing for retry', async () => {
    let answer!: (reply: Response) => void;
    fakeApi({ [`POST ${path}`]: () => new Promise<Response>((resolve) => (answer = resolve)) });
    const onSaved = vi.fn();
    const wrapper = providers(signedIn(testUser([Roles.Production])));
    const hook = renderHook(() => useSave({ id: 'test.retire', onSaved }), { wrapper });

    let saving!: Promise<void>;
    act(() => {
      saving = hook.result.current.save(retire);
    });
    hook.unmount(); // signed out, someone else signed in, or the page was left
    await vi.waitFor(() => expect(answer).toBeTypeOf('function')); // the request has arrived
    answer(json(200, retired));
    await saving;

    expect(onSaved).not.toHaveBeenCalled();
    expect(Object.keys(sessionStorage).filter((key) => key.startsWith('erp.pending.'))).toEqual([]);
  });
});

describe('a refusal: nothing was saved', () => {
  it("unlocks the form and shows the API's message", async () => {
    const { hook } = await saveWith(problem(409, 'work_center_in_use', 'A routing still uses this work centre.'));

    expect(hook.result.current.status).toBe('refused');
    expect(hook.result.current.locked).toBe(false);
    expect(hook.result.current.problem).toMatchObject({
      code: 'work_center_in_use',
      title: 'A routing still uses this work centre.',
    });
    expect(Object.keys(sessionStorage).filter((key) => key.startsWith('erp.pending.'))).toEqual([]);
  });

  it('gives each field its own message', async () => {
    const { hook } = await saveWith(
      problem(400, 'invalid_request', 'Some values are invalid.', {
        workCenterCode: ['At most 15 characters.'],
        '$.capacityHoursPerDay': ['This value is invalid.'],
      }),
    );

    expect(hook.result.current.fieldErrors).toEqual({
      workCenterCode: 'At most 15 characters.',
      capacityHoursPerDay: 'This value is invalid.',
    });
  });
});

describe('saved, but the reload failed', () => {
  it('keeps the confirmation, and Refresh only reads', async () => {
    const server = fakeApi({
      [`POST ${path}`]: [json(200, retired)],
      'GET /api/departments': [
        json(200, { items: [], page: 1, pageSize: 50, total: 0 }),
        json(500),
        json(200, { items: [], page: 1, pageSize: 50, total: 0 }),
      ],
    });
    const wrapper = providers(signedIn(testUser([Roles.Production])));
    const hook = renderHook(
      () => {
        useQuery({
          queryKey: ['things'],
          queryFn: ({ signal }) => read((s) => api.GET('/api/departments', { signal: s }), signal),
        });
        return useSave({ id: 'test.retire', refresh: [['things']] });
      },
      { wrapper },
    );
    await waitFor(() => expect(server.to('GET', '/api/departments')).toHaveLength(1));

    await act(() => hook.result.current.save(retire));
    expect(hook.result.current.status).toBe('refreshFailed');

    await act(() => hook.result.current.refresh());
    expect(hook.result.current.status).toBe('saved');
    expect(server.writes()).toHaveLength(1);
  });
});
