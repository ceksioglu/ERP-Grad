import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, afterEach, expect, it, vi } from 'vitest';
import { webcrypto } from 'node:crypto';
import { MemoryRouter } from 'react-router';
import { i18n } from '@/shared/i18n';
import { sessionStore } from '@/shared/api/session-store';
import { Roles } from '@/shared/roles';
import { fakeApi, json, problem } from '@/test/fake-api';
import { providers, renderApp, signedIn, testQueryClient, testUser } from '@/test/render';
import { HirePage } from './HirePage';

beforeEach(() => {
  vi.stubGlobal('crypto', webcrypto);
});
afterEach(() => {
  vi.unstubAllGlobals();
});
const path = '/hr/hire';
const seed = {
  today: '2026-12-22',
  employees: [],
  historyEmployees: [],
  departments: [],
  positions: [],
  supervisors: [],
};
const saved = { employeeId: 25, employeeNo: 'E-0025', employmentId: 26, hiredOn: '2026-12-22', status: 'ACTIVE' };
const period = { employmentId: 26, hiredOn: '2026-12-22', status: 'ACTIVE' };

async function fill() {
  const user = userEvent.setup();
  await user.type(await screen.findByLabelText('First name'), ' Deniz ');
  await user.type(screen.getByLabelText('Last name'), ' Demo ');
  fireEvent.change(screen.getByLabelText('Hire date'), { target: { value: '2026-12-22' } });
  await waitFor(() => expect(screen.getByRole('button', { name: 'Save employee' })).toBeEnabled());
  await user.click(screen.getByRole('button', { name: 'Save employee' }));
  return user;
}

it('hires exactly once and offers assignment only after the exact new employee is refreshed', async () => {
  let created = false;
  const newEmployee = { id: 25, code: 'E-0025', label: 'Deniz Demo' };
  const api = fakeApi({
    'GET /api/hr/assignments/options': () => json(200, created ? { ...seed, historyEmployees: [newEmployee] } : seed),
    'GET /api/hr/employments/25/history': () => json(200, [period]),
    'POST /api/hr/employments': () => {
      created = true;
      return json(201, saved);
    },
    'GET /api/hr/assignments/history/25': () => json(200, []),
  });
  const { router } = renderApp(path, [Roles.HR]);
  const user = await fill();
  expect(await screen.findByText('Employee E-0025 · Deniz Demo hired on Dec 22, 2026.')).toBeInTheDocument();
  await act(async () => i18n.changeLanguage('tr'));
  expect(screen.getByText('E-0025 · Deniz Demo adlı çalışan 22 Ara 2026 tarihinde işe alındı.')).toBeInTheDocument();
  await act(async () => i18n.changeLanguage('en'));
  const link = await screen.findByRole('link', { name: 'Open assignment history' });
  expect(link).toHaveAttribute('href', '/hr/assignment-history?employeeId=25');
  expect(link.closest('.ui-row')).toContainElement(screen.getByRole('button', { name: 'Hire another employee' }));
  expect(screen.queryByRole('button', { name: 'Save employee' })).not.toBeInTheDocument();
  expect(api.writes()).toHaveLength(1);
  expect(api.writes()[0]?.body).toEqual({
    firstName: 'Deniz',
    lastName: 'Demo',
    email: null,
    phone: null,
    hiredOn: '2026-12-22',
  });
  expect(api.writes()[0]?.headers.get('Idempotency-Key')).toBeTruthy();
  await user.click(link);
  await waitFor(() => expect(router.state.location.search).toBe('?employeeId=25'));
  expect(api.writes()).toHaveLength(1);
});

it('retry reuses the hire request and never enables assignments without the new employee', async () => {
  const api = fakeApi({
    'GET /api/hr/assignments/options': () => json(200, seed),
    'GET /api/hr/employments/25/history': () => json(200, [period]),
    'POST /api/hr/employments': [problem(503, 'server_error', 'Unavailable'), json(201, saved)],
  });
  const queryClient = testQueryClient();
  const employeeKey = ['core', 'employees', { page: 1 }];
  queryClient.setQueryData(employeeKey, [{ employeeId: 1 }]);
  const Providers = providers(signedIn(testUser([Roles.HR])), queryClient);
  render(
    <Providers>
      <MemoryRouter>
        <HirePage />
      </MemoryRouter>
    </Providers>,
  );
  const user = await fill();
  expect(queryClient.getQueryState(employeeKey)?.isInvalidated).toBe(false);
  await user.click(await screen.findByRole('button', { name: 'Retry' }));
  expect(await screen.findByText('Employee E-0025 · Deniz Demo hired on Dec 22, 2026.')).toBeInTheDocument();
  expect(screen.queryByRole('link', { name: 'Open assignment history' })).not.toBeInTheDocument();
  const [initial, retry] = api.writes();
  expect(api.writes()).toHaveLength(2);
  expect(initial?.headers.get('Idempotency-Key')).toBeTruthy();
  expect(retry?.headers.get('Idempotency-Key')).toBe(initial?.headers.get('Idempotency-Key'));
  expect(retry?.body).toEqual(initial?.body);
  await waitFor(() => expect(queryClient.getQueryState(employeeKey)?.isInvalidated).toBe(true));
});

it('does not call HR APIs for a Sales-only account', async () => {
  const api = fakeApi({});
  const { router } = renderApp(path, [Roles.Sales]);
  await waitFor(() => expect(router.state.location.pathname).toBe('/'));
  expect(api.calls.some((call) => call.path.startsWith('/api/hr/'))).toBe(false);
});

it('keeps the confirmed hire when options refresh fails and retries only the read', async () => {
  let created = false;
  let recover = false;
  const api = fakeApi({
    'GET /api/hr/assignments/options': () =>
      created && !recover
        ? problem(403, 'forbidden', 'Options refused')
        : json(200, created ? { ...seed, historyEmployees: [{ id: 25, code: 'E-0025', label: 'Deniz Demo' }] } : seed),
    'GET /api/hr/employments/25/history': () => json(200, [period]),
    'POST /api/hr/employments': () => {
      created = true;
      return json(201, saved);
    },
  });
  renderApp(path, [Roles.HR]);
  const user = await fill();
  const refresh = await screen.findByRole('button', { name: 'Refresh' });
  expect(screen.getByText('Employee E-0025 · Deniz Demo hired on Dec 22, 2026.')).toBeInTheDocument();
  expect(screen.queryByRole('link', { name: 'Open assignment history' })).not.toBeInTheDocument();
  recover = true;
  await user.click(refresh);
  expect(await screen.findByRole('link', { name: 'Open assignment history' })).toBeInTheDocument();
  expect(api.writes()).toHaveLength(1);
});

it('explains out-of-range dates at the field and allows the server date', async () => {
  const api = fakeApi({
    'GET /api/hr/assignments/options': () => json(200, seed),
  });
  renderApp(path, [Roles.HR]);
  const user = userEvent.setup();
  await user.type(await screen.findByLabelText('First name'), 'Deniz');
  await user.type(screen.getByLabelText('Last name'), 'Demo');
  const date = screen.getByLabelText('Hire date');
  const save = screen.getByRole('button', { name: 'Save employee' });
  fireEvent.change(date, { target: { value: '1949-12-31' } });
  expect(date).toHaveAccessibleDescription('The hire date must be 1 January 1950 or later.');
  expect(save).toBeDisabled();
  fireEvent.change(date, { target: { value: '2026-12-23' } });
  expect(date).toHaveAccessibleDescription('The hire date cannot be in the future.');
  expect(save).toBeDisabled();
  fireEvent.change(date, { target: { value: '2026-12-22' } });
  expect(date).not.toHaveAttribute('aria-invalid');
  expect(save).toBeEnabled();
  expect(api.writes()).toHaveLength(0);
});

const opaqueKey = 'erp.hr.hire.pending.v1';
const priorRawKey = 'erp.pending.7.hr.employment.hire';
const earlierKey = '12345678-1234-4123-8123-123456789abc';
const privateBody = {
  firstName: 'Deniz',
  lastName: 'Demo',
  email: 'hire-test@example.invalid',
  phone: '5551234567',
  hiredOn: '2026-12-22',
};

async function enterPrivateDetails(name = 'Deniz') {
  const user = userEvent.setup();
  await user.type(await screen.findByLabelText('First name'), name);
  await user.type(screen.getByLabelText('Last name'), privateBody.lastName);
  await user.type(screen.getByLabelText(/Email/), privateBody.email);
  await user.type(screen.getByLabelText(/Phone/), privateBody.phone);
  fireEvent.change(screen.getByLabelText('Hire date'), { target: { value: privateBody.hiredOn } });
  return user;
}

it('stores only an opaque receipt on an uncertain hire; restores by exact reentry after remount', async () => {
  const api = fakeApi({
    'GET /api/hr/assignments/options': () => json(200, seed),
    'GET /api/hr/employments/25/history': () => json(200, [period]),
    'POST /api/hr/employments': [problem(503, 'server_error', 'Unavailable'), json(201, saved)],
  });
  const initial = renderApp(path, [Roles.HR]);
  const user = await enterPrivateDetails();
  await user.click(screen.getByRole('button', { name: 'Save employee' }));
  await screen.findByRole('button', { name: 'Retry' });
  const stored = sessionStorage.getItem(opaqueKey)!;
  expect(JSON.parse(stored)).toEqual({
    account: 7,
    key: api.writes()[0]?.headers.get('Idempotency-Key'),
    fingerprint: expect.stringMatching(/^[a-f0-9]{64}$/),
  });
  expect(JSON.stringify({ ...sessionStorage, ...localStorage })).not.toContain(privateBody.email);
  expect(stored).not.toContain(privateBody.firstName);
  expect(stored).not.toContain(privateBody.phone);
  expect(sessionStorage.getItem(priorRawKey)).toBeNull();
  initial.unmount();
  renderApp(path, [Roles.HR]);
  await screen.findByText(/An earlier hire is unconfirmed/);
  expect(screen.getByLabelText('First name')).toHaveValue('');
  const again = await enterPrivateDetails('Wrong');
  await again.click(screen.getByRole('button', { name: 'Recover hire' }));
  await screen.findByText(/These details do not match/);
  expect(api.writes()).toHaveLength(1);
  await again.clear(screen.getByLabelText('First name'));
  await again.type(screen.getByLabelText('First name'), privateBody.firstName);
  await again.click(screen.getByRole('button', { name: 'Recover hire' }));
  expect(await screen.findByText('Employee E-0025 · Deniz Demo hired on Dec 22, 2026.')).toBeInTheDocument();
  expect(api.writes()).toHaveLength(2);
  expect(api.writes()[1]?.headers.get('Idempotency-Key')).toBe(api.writes()[0]?.headers.get('Idempotency-Key'));
  expect(api.writes()[1]?.body).toEqual(privateBody);
  expect(sessionStorage.getItem(opaqueKey)).toBeNull();
});

it('migrates an old raw pending request, blocks a foreign account, then recovers original key', async () => {
  sessionStorage.setItem(
    priorRawKey,
    JSON.stringify({
      key: earlierKey,
      request: { method: 'post', path: '/api/hr/employments', params: {}, body: privateBody },
      startedAt: '2026-12-22T01:00:00Z',
    }),
  );
  const api = fakeApi({
    'GET /api/hr/assignments/options': () => json(200, seed),
    'GET /api/hr/employments/25/history': () => json(200, [period]),
    'POST /api/hr/employments': () => json(201, saved),
  });
  const Foreign = providers(signedIn(testUser([Roles.HR], 8)));
  const foreign = render(
    <Foreign>
      <MemoryRouter>
        <HirePage />
      </MemoryRouter>
    </Foreign>,
  );
  await screen.findByText(/Another account has an unconfirmed hire/);
  expect(screen.getByRole('button', { name: 'Save employee' })).toBeDisabled();
  expect(screen.getByLabelText('First name')).toHaveValue('');
  expect(sessionStorage.getItem(priorRawKey)).toBeNull();
  expect(JSON.parse(sessionStorage.getItem(opaqueKey)!)).toMatchObject({ account: 7, key: earlierKey });
  expect(JSON.stringify({ ...sessionStorage, ...localStorage })).not.toContain(privateBody.email);
  expect(api.writes()).toHaveLength(0);
  foreign.unmount();
  renderApp(path, [Roles.HR]);
  await screen.findByText(/An earlier hire is unconfirmed/);
  const user = await enterPrivateDetails();
  await user.click(screen.getByRole('button', { name: 'Recover hire' }));
  expect(await screen.findByText('Employee E-0025 · Deniz Demo hired on Dec 22, 2026.')).toBeInTheDocument();
  expect(api.writes()[0]?.headers.get('Idempotency-Key')).toBe(earlierKey);
  expect(api.writes()[0]?.body).toEqual(privateBody);
  expect(sessionStorage.getItem(opaqueKey)).toBeNull();
});

it('unlocks a first hire refused with 403 without leaving the next account blocked', async () => {
  const api = fakeApi({
    'GET /api/hr/assignments/options': () => json(200, seed),
    'POST /api/hr/employments': [problem(403, 'employee_not_active', 'Not active')],
  });
  const original = renderApp(path, [Roles.HR]);
  const user = await enterPrivateDetails();
  await user.click(screen.getByRole('button', { name: 'Save employee' }));
  await screen.findByText('Not active');
  expect(api.writes()).toHaveLength(1);
  expect(screen.getByLabelText(/Email/)).toBeEnabled();
  expect(screen.queryByRole('button', { name: 'Retry' })).not.toBeInTheDocument();
  expect(sessionStorage.getItem(opaqueKey)).toBeNull();
  expect(sessionStore.token()).toBeTruthy();
  original.unmount();
  const Other = providers(signedIn(testUser([Roles.HR], 8)));
  render(
    <Other>
      <MemoryRouter>
        <HirePage />
      </MemoryRouter>
    </Other>,
  );
  await enterPrivateDetails();
  await waitFor(() => expect(screen.getByRole('button', { name: 'Save employee' })).toBeEnabled());
  expect(screen.queryByText(/Another account has an unconfirmed hire/)).not.toBeInTheDocument();
  expect(api.writes()).toHaveLength(1);
});

it.each([400, 404, 409, 422])(
  'unlocks and clears an unconfirmed receipt after a definitive %s retry',
  async (status) => {
    const api = fakeApi({
      'GET /api/hr/assignments/options': () => json(200, seed),
      'POST /api/hr/employments': [
        problem(503, 'server_error', 'Unavailable'),
        problem(status, 'validation_failed', 'The email is not valid.'),
      ],
    });
    renderApp(path, [Roles.HR]);
    const user = await enterPrivateDetails();
    const email = screen.getByLabelText(/Email/);
    await user.clear(email);
    await user.type(email, 'deniz@');
    await user.click(screen.getByRole('button', { name: 'Save employee' }));
    await user.click(await screen.findByRole('button', { name: 'Retry' }));
    await waitFor(() => expect(email).toBeEnabled());
    expect(api.writes()).toHaveLength(2);
    expect(api.writes()[1]?.headers.get('Idempotency-Key')).toBe(api.writes()[0]?.headers.get('Idempotency-Key'));
    expect(sessionStorage.getItem(opaqueKey)).toBeNull();
    expect(screen.getByText('The email is not valid.')).toBeInTheDocument();
  },
);

it.each([
  [401, 'unauthorized'],
  [403, 'forbidden'],
  [409, 'idempotency_key_conflict'],
  [503, 'server_error'],
] as const)('keeps an unconfirmed receipt after ambiguous retry %s %s', async (status, code) => {
  const api = fakeApi({
    'GET /api/hr/assignments/options': () => json(200, seed),
    'POST /api/hr/employments': [problem(503, 'server_error', 'Unavailable'), problem(status, code, 'Still uncertain')],
  });
  renderApp(path, [Roles.HR]);
  const user = await enterPrivateDetails();
  await user.click(screen.getByRole('button', { name: 'Save employee' }));
  const retry = await screen.findByRole('button', { name: 'Retry' });
  const record = sessionStorage.getItem(opaqueKey);
  await user.click(retry);
  await waitFor(() => expect(api.writes()).toHaveLength(2));
  expect(await screen.findByRole('button', { name: 'Retry' })).toBeEnabled();
  expect(sessionStorage.getItem(opaqueKey)).toBe(record);
});

it('recovers the same opaque fingerprint on HTTP without subtle crypto', async () => {
  const { fingerprint } = await import('./hire-recovery');
  const original = await fingerprint(earlierKey, privateBody);
  vi.stubGlobal('crypto', { getRandomValues: webcrypto.getRandomValues.bind(webcrypto) });
  expect(await fingerprint(earlierKey, privateBody)).toBe(original);
  const api = fakeApi({
    'GET /api/hr/assignments/options': () => json(200, seed),
    'GET /api/hr/employments/25/history': () => json(200, [period]),
    'POST /api/hr/employments': [problem(503, 'server_error', 'Unavailable'), json(201, saved)],
  });
  const view = renderApp(path, [Roles.HR]);
  const user = await enterPrivateDetails();
  await user.click(screen.getByRole('button', { name: 'Save employee' }));
  await screen.findByRole('button', { name: 'Retry' });
  const stored = sessionStorage.getItem(opaqueKey)!;
  expect(stored).not.toContain(privateBody.email);
  view.unmount();
  renderApp(path, [Roles.HR]);
  await screen.findByText(/An earlier hire is unconfirmed/);
  const again = await enterPrivateDetails('Wrong');
  await again.click(screen.getByRole('button', { name: 'Recover hire' }));
  await screen.findByText(/These details do not match/);
  expect(api.writes()).toHaveLength(1);
  await again.clear(screen.getByLabelText('First name'));
  await again.type(screen.getByLabelText('First name'), privateBody.firstName);
  await again.click(screen.getByRole('button', { name: 'Recover hire' }));
  expect(await screen.findByText('Employee E-0025 · Deniz Demo hired on Dec 22, 2026.')).toBeInTheDocument();
  expect(api.writes()[1]?.headers.get('Idempotency-Key')).toBe(api.writes()[0]?.headers.get('Idempotency-Key'));
  expect(sessionStorage.getItem(opaqueKey)).toBeNull();
});

it('retains the opaque receipt after a successful hire whose exact period readback fails', async () => {
  const api = fakeApi({
    'GET /api/hr/assignments/options': () => json(200, seed),
    'GET /api/hr/employments/25/history': [problem(401, 'unauthorized', 'Session ended'), json(200, [period])],
    'POST /api/hr/employments': [json(201, saved), json(201, saved)],
  });
  renderApp(path, [Roles.HR]);
  const user = await enterPrivateDetails();
  await user.click(screen.getByRole('button', { name: 'Save employee' }));
  await screen.findByRole('button', { name: 'Retry' });
  expect(sessionStorage.getItem(opaqueKey)).not.toBeNull();
  expect(screen.queryByText('Employee E-0025 · Deniz Demo hired on Dec 22, 2026.')).not.toBeInTheDocument();
  await user.click(screen.getByRole('button', { name: 'Retry' }));
  expect(await screen.findByText('Employee E-0025 · Deniz Demo hired on Dec 22, 2026.')).toBeInTheDocument();
  expect(api.writes()[1]?.headers.get('Idempotency-Key')).toBe(api.writes()[0]?.headers.get('Idempotency-Key'));
  expect(sessionStorage.getItem(opaqueKey)).toBeNull();
});

it('fails closed without a secure random key source', async () => {
  sessionStorage.setItem(
    priorRawKey,
    JSON.stringify({ key: earlierKey, request: { method: 'post', path: '/api/hr/employments', body: privateBody } }),
  );
  vi.stubGlobal('crypto', {});
  const api = fakeApi({ 'GET /api/hr/assignments/options': () => json(200, seed) });
  renderApp(path, [Roles.HR]);
  await screen.findByText(/Secure browser cryptography is required/);
  expect(JSON.parse(sessionStorage.getItem(priorRawKey)!)).toMatchObject({ key: earlierKey });
  expect(screen.getByRole('button', { name: 'Save employee' })).toBeDisabled();
  expect(api.writes()).toHaveLength(0);
});

it('does not update a later session after the previous account receives a late network failure', async () => {
  let fail!: (value: 'no answer') => void;
  const previous = new Promise<'no answer'>((resolve) => {
    fail = resolve;
  });
  const api = fakeApi({
    'GET /api/hr/assignments/options': () => json(200, seed),
    'POST /api/hr/employments': () => previous,
  });
  const old = renderApp(path, [Roles.HR]);
  const user = await enterPrivateDetails();
  await user.click(screen.getByRole('button', { name: 'Save employee' }));
  await waitFor(() => expect(api.writes()).toHaveLength(1));
  const record = sessionStorage.getItem(opaqueKey);
  expect(record).not.toBeNull();
  sessionStore.save({ accessToken: 'later-session', expiresAt: new Date(Date.now() + 300_000).toISOString() });
  await act(async () => {
    fail('no answer');
    await previous;
    await Promise.resolve();
  });
  expect(screen.queryByRole('button', { name: 'Retry' })).not.toBeInTheDocument();
  expect(sessionStorage.getItem(opaqueKey)).toEqual(record);
  old.unmount();
  const Foreign = providers(signedIn(testUser([Roles.HR], 8)));
  render(
    <Foreign>
      <MemoryRouter>
        <HirePage />
      </MemoryRouter>
    </Foreign>,
  );
  await screen.findByText(/Another account has an unconfirmed hire/);
  expect(screen.getByLabelText('First name')).toHaveValue('');
  expect(api.writes()).toHaveLength(1);
});
