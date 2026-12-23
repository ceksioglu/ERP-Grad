import { focusManager } from '@tanstack/react-query';
import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { expect, it } from 'vitest';
import { i18n } from '@/shared/i18n';
import { Roles } from '@/shared/roles';
import { fakeApi, json, problem } from '@/test/fake-api';
import { MemoryRouter } from 'react-router';
import { providers, renderApp, signedIn, testQueryClient, testUser } from '@/test/render';
import { RehirePage } from './RehirePage';

function renderForm(roles: Parameters<typeof testUser>[0]) {
  const queryClient = testQueryClient();
  const Providers = providers(signedIn(testUser(roles)), queryClient);
  render(
    <Providers>
      <MemoryRouter>
        <RehirePage />
      </MemoryRouter>
    </Providers>,
  );
  return queryClient;
}

const path = '/hr/rehire';
const former = { employeeId: 7, employeeNo: 'E-0007', firstName: 'Ada', lastName: 'Demo', leftOn: '2026-12-20' };
const current = { employeeId: 7, employeeNo: 'E-0007', employmentId: 18, hiredOn: '2026-12-22', status: 'ACTIVE' };
const options = {
  today: '2026-12-22',
  employees: [],
  historyEmployees: [{ id: 7, code: 'E-0007', label: 'Ada Demo' }],
  departments: [],
  positions: [],
  supervisors: [],
};
const optionsPath = 'GET /api/hr/assignments/options';
const rehireChoices = 'GET /api/hr/employments/rehire-options';
const write = 'POST /api/hr/employments/7/rehire';

async function select() {
  const user = userEvent.setup();
  const choice = await screen.findByRole('option', { name: /E-0007/ });
  const list = screen.getByLabelText('Former employee');
  await waitFor(() => expect(list).toBeEnabled());
  await user.selectOptions(list, choice);
  return user;
}

it('accepts the new server day after the overnight tab regains focus', async () => {
  const tomorrow = '2026-12-23';
  fakeApi({
    [optionsPath]: [json(200, options), json(200, { ...options, today: tomorrow })],
    [rehireChoices]: () => json(200, [former]),
  });
  try {
    renderForm([Roles.HR]);
    await select();
    const date = screen.getByLabelText('Rehire date');
    const submit = screen.getByRole('button', { name: 'Rehire employee' });
    fireEvent.change(date, { target: { value: tomorrow } });
    expect(submit).toBeDisabled();
    await act(async () => {
      focusManager.setFocused(false);
      focusManager.setFocused(true);
    });
    await waitFor(() => expect(date).toHaveAttribute('max', tomorrow));
    expect(date).toHaveValue(tomorrow);
    expect(submit).toBeEnabled();
  } finally {
    focusManager.setFocused(undefined);
  }
});

it('keeps employee identity, validates previous inclusive close, and confirms the new period', async () => {
  let created = false;
  const api = fakeApi({
    [optionsPath]: () => json(200, options),
    [rehireChoices]: () => json(200, created ? [] : [former]),
    [write]: () => {
      created = true;
      return json(201, current);
    },
  });
  renderApp(path, [Roles.HR]);
  const user = await select();
  const date = screen.getByLabelText('Rehire date');
  const submit = screen.getByRole('button', { name: 'Rehire employee' });
  fireEvent.change(date, { target: { value: '2026-12-20' } });
  expect(submit).toBeDisabled();
  fireEvent.change(date, { target: { value: '2026-12-23' } });
  expect(submit).toBeDisabled();
  fireEvent.change(date, { target: { value: '2026-12-22' } });
  await user.click(submit);
  expect(await screen.findByText('E-0007 · Ada Demo rehired on Dec 22, 2026.')).toBeInTheDocument();
  await act(async () => i18n.changeLanguage('tr'));
  expect(
    screen.getByText('E-0007 · Ada Demo adlı çalışan 22 Ara 2026 tarihinde yeniden işe alındı.'),
  ).toBeInTheDocument();
  await act(async () => i18n.changeLanguage('en'));
  expect(await screen.findByRole('link', { name: 'Open assignment history' })).toHaveAttribute(
    'href',
    '/hr/assignment-history?employeeId=7',
  );
  expect(api.writes()).toHaveLength(1);
  expect(api.writes()[0]?.body).toEqual({ hiredOn: '2026-12-22' });
});

it('does not submit a stale period, and requires a new choice after the latest period changes', async () => {
  let period = former;
  const api = fakeApi({
    [optionsPath]: () => json(200, options),
    [rehireChoices]: () => json(200, [period]),
  });
  const queryClient = renderForm([Roles.Admin]);
  await select();
  expect(screen.getByRole('button', { name: 'Rehire employee' })).toBeEnabled();
  period = { ...former, leftOn: '2026-12-21' };
  await act(async () => {
    await queryClient.invalidateQueries({ queryKey: ['hr', 'employment', 'rehire-options'] });
  });
  expect(await screen.findByText(/employee or their previous period changed/)).toBeInTheDocument();
  expect(screen.getByRole('button', { name: 'Rehire employee' })).toBeDisabled();
  expect(api.writes()).toHaveLength(0);
});

it('retry sends the original keyed request even after the employee is no longer in choices', async () => {
  let first = true;
  const api = fakeApi({
    [optionsPath]: () => json(200, options),
    [rehireChoices]: () => json(200, first ? [former] : []),
    [write]: () => {
      if (first) {
        first = false;
        return problem(503, 'server_error', 'Uncertain');
      }
      return json(201, current);
    },
  });
  const queryClient = renderForm([Roles.HR]);
  const user = await select();
  await user.click(screen.getByRole('button', { name: 'Rehire employee' }));
  const retry = await screen.findByRole('button', { name: 'Retry' });
  await act(async () => {
    await queryClient.invalidateQueries({ queryKey: ['hr', 'employment', 'rehire-options'] });
  });
  await user.click(retry);
  expect(await screen.findByText('E-0007 · Ada Demo rehired on Dec 22, 2026.')).toBeInTheDocument();
  const [original, repeated] = api.writes();
  expect(api.writes()).toHaveLength(2);
  expect(original?.headers.get('Idempotency-Key')).toBeTruthy();
  expect(repeated?.headers.get('Idempotency-Key')).toBe(original?.headers.get('Idempotency-Key'));
  expect(repeated?.path).toBe(original?.path);
  expect(repeated?.body).toEqual(original?.body);
});

it('does not call HR APIs for a Sales-only account', async () => {
  const api = fakeApi({});
  const { router } = renderApp(path, [Roles.Sales]);
  await waitFor(() => expect(router.state.location.pathname).toBe('/'));
  expect(api.calls.some((call) => call.path.startsWith('/api/hr/'))).toBe(false);
});
