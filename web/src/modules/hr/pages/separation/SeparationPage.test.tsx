import { focusManager } from '@tanstack/react-query';
import { act, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { expect, it } from 'vitest';
import { MemoryRouter } from 'react-router';
import { i18n } from '@/shared/i18n';
import { Roles } from '@/shared/roles';
import { fakeApi, json, problem } from '@/test/fake-api';
import { providers, renderApp, signedIn, testQueryClient, testUser } from '@/test/render';
import { SeparationPage } from './SeparationPage';

const path = '/hr/separation';
const options = 'GET /api/hr/employments/separation-options';
const endpoint = 'POST /api/hr/employments/25/separation';
const today = '2026-12-22';
const employee = {
  employeeId: 25,
  employeeNo: 'E-0025',
  employeeName: 'Deniz Demo',
  employmentId: 26,
  status: 'ON_LEAVE',
  statusLabel: 'On leave',
  statusEventId: 7,
};
const historyOptions = {
  today,
  employees: [],
  historyEmployees: [{ id: 25, code: 'E-0025', label: 'Deniz Demo' }],
  departments: [],
  positions: [],
  supervisors: [],
};
const saved = { employeeId: 25, employmentId: 26, leftOn: today, status: 'TERMINATED', reason: 'RESIGNED' };
const save = () => screen.getByRole('button', { name: 'Record departure' });
const confirm = () => screen.getByRole('checkbox', { name: 'I confirm the employee is leaving permanently.' });

async function prepare() {
  const user = userEvent.setup();
  const picker = screen.getByLabelText('Employee leaving');
  await screen.findByRole('option', { name: /E-0025/ });
  await user.selectOptions(picker, '25');
  expect(screen.getByLabelText('Last working day')).toHaveValue(today);
  expect(screen.getByLabelText('Last working day')).toHaveAttribute('readonly');
  await user.selectOptions(screen.getByLabelText('Reason for leaving'), 'RESIGNED');
  expect(save()).toBeDisabled();
  await user.click(confirm());
  expect(save()).toBeEnabled();
  return user;
}

it('refreshes the server day on return to an overnight tab and clears yesterday’s confirmation', async () => {
  const tomorrow = '2026-12-23';
  const api = fakeApi({
    [options]: [json(200, { today, employees: [employee] }), json(200, { today: tomorrow, employees: [employee] })],
  });
  try {
    renderApp(path, [Roles.HR]);
    await prepare();
    await act(async () => {
      focusManager.setFocused(false);
      focusManager.setFocused(true);
    });
    await waitFor(() => expect(screen.getByLabelText('Last working day')).toHaveValue(tomorrow));
    expect(confirm()).not.toBeChecked();
    expect(save()).toBeDisabled();
    expect(api.writes()).toHaveLength(0);
  } finally {
    focusManager.setFocused(undefined);
  }
});

it('uses the open employment snapshot, server date and an explicit confirmation', async () => {
  let departed = false;
  const api = fakeApi({
    [options]: () => json(200, { today, employees: departed ? [] : [employee] }),
    [endpoint]: () => {
      departed = true;
      return json(200, saved);
    },
  });
  renderApp(path, [Roles.HR]);
  const user = await prepare();
  await user.click(save());
  expect(await screen.findByText('Departure recorded for E-0025 · Deniz Demo on Dec 22, 2026.')).toBeInTheDocument();
  await act(async () => i18n.changeLanguage('tr'));
  expect(
    screen.getByText('E-0025 · Deniz Demo adlı çalışanın ayrılışı 22 Ara 2026 tarihinde kaydedildi.'),
  ).toBeInTheDocument();
  await act(async () => i18n.changeLanguage('en'));
  expect(api.writes()).toHaveLength(1);
  expect(api.writes()[0]?.body).toEqual({
    leftOn: today,
    reason: 'RESIGNED',
    expectedEmploymentId: 26,
    expectedStatus: 'ON_LEAVE',
    expectedStatusEventId: 7,
  });
});

it('refreshes a stale candidate without writing again and requires fresh confirmation', async () => {
  let stale = false;
  const api = fakeApi({
    [options]: () => json(200, { today, employees: [{ ...employee, statusEventId: stale ? 8 : 7 }] }),
    [endpoint]: () => {
      stale = true;
      return problem(409, 'employment_status_stale', 'Refresh the employee records.');
    },
  });
  renderApp(path, [Roles.HR]);
  const user = await prepare();
  await user.click(save());
  await user.click(await screen.findByRole('button', { name: 'Refresh employee records' }));
  await waitFor(() => expect(save()).toBeDisabled());
  expect(confirm()).not.toBeChecked();
  expect(api.writes()).toHaveLength(1);
});

it('recovers same-key Retry from the menu even when the departed employee disappeared from options', async () => {
  let departed = false;
  const api = fakeApi({
    [options]: () =>
      json(200, {
        today,
        employees: departed
          ? [{ ...employee, employeeId: 99, employeeNo: 'E-0099', employeeName: 'Other Demo' }]
          : [employee],
      }),
    'GET /api/hr/assignments/options': () => json(200, historyOptions),
    [endpoint]: () => {
      if (departed) return json(200, saved);
      departed = true;
      return problem(503, 'server_error', 'Unavailable');
    },
  });
  const first = renderApp(path, [Roles.HR]);
  const user = await prepare();
  await user.click(save());
  await screen.findByRole('button', { name: 'Retry' });
  first.unmount();
  const { router } = renderApp(path, [Roles.HR]);
  expect(await screen.findByLabelText('Employee leaving')).toBeDisabled();
  expect(screen.getByLabelText('Employee leaving')).toHaveValue('25');
  await waitFor(() => expect(router.state.location.search).toBe('?employeeId=25'));
  await user.click(await screen.findByRole('button', { name: 'Retry' }));
  expect(await screen.findByText('Departure recorded for E-0025 · Deniz Demo on Dec 22, 2026.')).toBeInTheDocument();
  expect(api.writes()).toHaveLength(2);
  const [attempt, retry] = api.writes();
  expect(attempt?.headers.get('Idempotency-Key')).toBeTruthy();
  expect(retry?.headers.get('Idempotency-Key')).toBe(attempt?.headers.get('Idempotency-Key'));
  expect(retry?.body).toEqual(attempt?.body);
  expect(retry?.path).toBe(attempt?.path);
  await waitFor(() => expect(screen.getByLabelText('Employee leaving')).toBeEnabled());
});

it('does not load the departure options for a Sales-only session', async () => {
  const api = fakeApi({});
  const { router } = renderApp(path, [Roles.Sales]);
  await waitFor(() => expect(router.state.location.pathname).toBe('/'));
  expect(api.calls.some((call) => call.path.startsWith('/api/hr/'))).toBe(false);
});

it('clears confirmation when the same employee returns with a newer status event in a background read', async () => {
  let revision = 7;
  const api = fakeApi({
    [options]: () => json(200, { today, employees: [{ ...employee, statusEventId: revision }] }),
    [endpoint]: () => json(200, saved),
  });
  const queryClient = testQueryClient();
  const Providers = providers(signedIn(testUser([Roles.HR])), queryClient);
  render(
    <Providers>
      <MemoryRouter initialEntries={[path]}>
        <SeparationPage />
      </MemoryRouter>
    </Providers>,
  );
  const user = await prepare();
  revision = 8;
  await act(async () => queryClient.invalidateQueries({ queryKey: ['hr', 'employment', 'separation-options'] }));
  expect(await screen.findByText(/employee’s record changed/)).toBeInTheDocument();
  expect(confirm()).not.toBeChecked();
  expect(save()).toBeDisabled();
  expect(api.writes()).toHaveLength(0);
  await user.click(confirm());
  await user.click(save());
  await waitFor(() => expect(api.writes()).toHaveLength(1));
  expect(api.writes()[0]?.body).toMatchObject({ expectedStatusEventId: 8 });
});

it('requires confirmation again after the departure reason changes', async () => {
  const api = fakeApi({ [options]: () => json(200, { today, employees: [employee] }) });
  renderApp(path, [Roles.HR]);
  const user = await prepare();
  await user.selectOptions(screen.getByLabelText('Reason for leaving'), 'RETIRED');
  expect(confirm()).not.toBeChecked();
  expect(save()).toBeDisabled();
  expect(api.writes()).toHaveLength(0);
});
