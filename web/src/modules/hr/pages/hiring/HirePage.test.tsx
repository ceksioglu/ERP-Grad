import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { expect, it } from 'vitest';
import { MemoryRouter } from 'react-router';
import { i18n } from '@/shared/i18n';
import { Roles } from '@/shared/roles';
import { fakeApi, json, problem } from '@/test/fake-api';
import { providers, renderApp, signedIn, testQueryClient, testUser } from '@/test/render';
import { HirePage } from './HirePage';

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
