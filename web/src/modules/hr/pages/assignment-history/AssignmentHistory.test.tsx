import { focusManager } from '@tanstack/react-query';
import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { expect, it } from 'vitest';
import { i18n } from '@/shared/i18n';
import { Roles } from '@/shared/roles';
import { fakeApi, json, problem } from '@/test/fake-api';
import { renderApp } from '@/test/render';

const path = '/hr/assignment-history';
const employees = [
  { id: 7, code: 'E-0007', label: 'Employee Seven' },
  { id: 8, code: 'E-0008', label: 'Employee Eight' },
];
const row = {
  assignmentId: 19,
  departmentCode: 'WORK',
  positionCode: 'TECH',
  department: 'Workshop',
  position: 'Technician',
  supervisor: null,
  startsOn: '2026-01-10',
  endsOn: null,
};

it('reads the selected employee only, displays the exact assignment ID, and refreshes without writing', async () => {
  const user = userEvent.setup();
  const api = fakeApi({
    'GET /api/hr/assignments/options': () => json(200, { historyEmployees: employees }),
    'GET /api/hr/assignments/history/7': () => json(200, [row]),
    'GET /api/hr/assignments/history/8': () => json(200, []),
  });
  const { router } = renderApp(path, [Roles.HR]);

  const field = await screen.findByRole('combobox', { name: 'Employee' });
  expect(api.to('GET', '/api/hr/assignments/history/7')).toHaveLength(0);
  await user.selectOptions(field, '7');
  const table = await screen.findByRole('table', { name: 'Assignment history' });
  expect(within(table).getByRole('cell', { name: /^19$/ })).toBeInTheDocument();
  expect(router.state.location.search).toBe('?employeeId=7');
  await user.click(screen.getByRole('button', { name: 'Refresh' }));
  await waitFor(() => expect(api.to('GET', '/api/hr/assignments/history/7')).toHaveLength(2));
  await user.selectOptions(field, '8');
  expect(await screen.findByText('No assignments for this employee.')).toBeInTheDocument();
  expect(screen.queryByRole('cell', { name: '19' })).not.toBeInTheDocument();
  expect(api.writes()).toEqual([]);
});

it('has a read retry for a refused history request', async () => {
  const user = userEvent.setup();
  const api = fakeApi({
    'GET /api/hr/assignments/options': () => json(200, { historyEmployees: employees }),
    'GET /api/hr/assignments/history/7': [problem(403, 'forbidden', 'History request refused'), json(200, [row])],
  });
  renderApp(`${path}?employeeId=7`, [Roles.HR]);

  expect(await screen.findByText('History request refused')).toBeInTheDocument();
  await user.click(screen.getByRole('button', { name: 'Retry' }));
  expect(await screen.findByRole('cell', { name: /^19$/ })).toBeInTheDocument();
  expect(api.writes()).toEqual([]);
});

it('does not request history for an employee outside the available choices', async () => {
  const api = fakeApi({
    'GET /api/hr/assignments/options': () => json(200, { historyEmployees: employees }),
  });
  renderApp(`${path}?employeeId=999999`, [Roles.HR]);
  await screen.findByRole('combobox', { name: 'Employee' });
  expect(api.calls.every((call) => !call.path.startsWith('/api/hr/assignments/history/'))).toBe(true);
});

const fullOptions = {
  today: '2026-12-18',
  historyEmployees: employees,
  employees: employees.map((employee) => ({ ...employee, hiredOn: '2020-01-01' })),
  departments: [{ id: 1, code: 'WORK', label: 'Workshop' }],
  positions: [{ id: 4, code: 'TECH', label: 'Technician' }],
  supervisors: [{ id: 8, employeeId: 8, code: 'E-0008', label: 'Employee Eight' }],
};

it('creates an assignment through the shared client and waits for the same ID in the refreshed history', async () => {
  const user = userEvent.setup();
  let saved = false;
  const api = fakeApi({
    'GET /api/hr/assignments/options': () => json(200, fullOptions),
    'GET /api/hr/assignments/history/7': () => json(200, saved ? [{ ...row, assignmentId: 44 }] : []),
    'POST /api/hr/assignments': () => {
      saved = true;
      return json(201, { assignmentId: 44, employeeId: 7, startsOn: '2026-12-18' });
    },
  });
  renderApp(`${path}?employeeId=7`, [Roles.HR]);

  await user.selectOptions(await screen.findByRole('combobox', { name: 'Department' }), '1');
  await user.selectOptions(screen.getByRole('combobox', { name: 'Position' }), '4');
  const supervisor = screen.getByRole('combobox', { name: 'Supervisor' });
  await waitFor(() => expect(supervisor).toBeEnabled());
  await user.selectOptions(supervisor, 'none');
  await user.click(screen.getByRole('button', { name: 'Save assignment' }));

  const table = await screen.findByRole('table', { name: 'Assignment history' });
  expect(within(table).getByRole('cell', { name: /^44$/ })).toBeInTheDocument();
  expect(screen.getByText('Assignment #44 is in this employee’s history.')).toBeInTheDocument();
  const [write] = api.writes();
  expect(api.writes()).toHaveLength(1);
  expect(write?.headers.get('Idempotency-Key')).toBeTruthy();
  expect(write?.body).toEqual({
    employeeId: 7,
    departmentId: 1,
    positionId: 4,
    startsOn: '2026-12-18',
    supervisorAssignmentId: null,
  });
});

it('clears the prior supervisor when the date changes and requires a fresh choice', async () => {
  const user = userEvent.setup();
  const api = fakeApi({
    'GET /api/hr/assignments/options': (call) =>
      json(200, {
        ...fullOptions,
        supervisors: call.query.get('startsOn') === '2026-12-17' ? [] : fullOptions.supervisors,
      }),
    'GET /api/hr/assignments/history/7': () => json(200, []),
  });
  renderApp(`${path}?employeeId=7`, [Roles.HR]);
  await user.selectOptions(await screen.findByRole('combobox', { name: 'Department' }), '1');
  await user.selectOptions(screen.getByRole('combobox', { name: 'Position' }), '4');
  const supervisor = screen.getByRole('combobox', { name: 'Supervisor' });
  await waitFor(() => expect(supervisor).toBeEnabled());
  await user.selectOptions(supervisor, '8');
  const date = screen.getByLabelText('Start date');
  fireEvent.change(date, { target: { value: '2026-12-17' } });
  expect(await screen.findByText(/start date changed/i)).toBeInTheDocument();
  await waitFor(() => expect(supervisor).toBeEnabled());
  expect(supervisor).toHaveValue('');
  expect(screen.getByRole('button', { name: 'Save assignment' })).toBeDisabled();
  fireEvent.change(date, { target: { value: '2026-12-18' } });
  await waitFor(() => expect(supervisor).toBeEnabled());
  expect(supervisor).toHaveValue('');
  expect(screen.getByRole('button', { name: 'Save assignment' })).toBeDisabled();
  expect(api.writes()).toHaveLength(0);
});

it('does not load or expose HR assignment data to a Sales-only account', async () => {
  const api = fakeApi({});
  const { router } = renderApp(`${path}?employeeId=7`, [Roles.Sales]);
  await waitFor(() => expect(router.state.location.pathname).toBe('/'));
  expect(api.calls.some((call) => call.path.startsWith('/api/hr/'))).toBe(false);
});

it('reloads supervisors when an unchanged date becomes valid after switching employees', async () => {
  const user = userEvent.setup();
  const byHire = {
    ...fullOptions,
    employees: [
      { ...employees[0]!, hiredOn: '2022-01-01' },
      { ...employees[1]!, hiredOn: '2012-01-01' },
    ],
    supervisors: [{ id: 6, employeeId: 6, code: 'E-0006', label: 'Employee Six' }],
  };
  const api = fakeApi({
    'GET /api/hr/assignments/options': () => json(200, byHire),
    'GET /api/hr/assignments/history/{employeeId}': () => json(200, []),
  });
  renderApp(`${path}?employeeId=7`, [Roles.HR]);

  fireEvent.change(await screen.findByLabelText('Start date'), { target: { value: '2021-12-18' } });
  expect(screen.getByRole('combobox', { name: 'Supervisor' })).toBeDisabled();
  expect(api.to('GET', '/api/hr/assignments/options').some((call) => call.query.get('startsOn') === '2021-12-18')).toBe(
    false,
  );
  await user.selectOptions(screen.getByRole('combobox', { name: 'Employee' }), '8');
  expect(screen.getByLabelText('Start date')).toHaveValue('2021-12-18');
  await screen.findByRole('option', { name: 'E-0006 · Employee Six' });
  expect(api.to('GET', '/api/hr/assignments/options').some((call) => call.query.get('startsOn') === '2021-12-18')).toBe(
    true,
  );
  expect(screen.getByRole('combobox', { name: 'Supervisor' })).toHaveValue('');
  expect(screen.getByRole('button', { name: 'Save assignment' })).toBeDisabled();
  expect(api.writes()).toHaveLength(0);
});

it('translates only recognized seed display labels and keeps selected IDs and custom labels on language change', async () => {
  const user = userEvent.setup();
  const api = fakeApi({
    'GET /api/hr/assignments/options': () =>
      json(200, {
        ...fullOptions,
        departments: [
          { id: 6, code: 'DEP', label: 'Depo ve Sevkiyat' },
          { id: 12, code: 'CUSTOM', label: 'Özel Ekip' },
          { id: 18, code: 'URT', label: 'Yeni Bölüm' },
        ],
        positions: [
          { id: 9, code: 'POS-09', label: 'Depo Sorumlusu' },
          { id: 15, code: 'CUSTOM-P', label: 'Depo Sorumlusu' },
        ],
      }),
    'GET /api/hr/assignments/history/7': () =>
      json(200, [
        {
          ...row,
          departmentCode: 'DEP',
          positionCode: 'POS-09',
          department: 'Depo ve Sevkiyat',
          position: 'Depo Sorumlusu',
        },
        {
          ...row,
          assignmentId: 20,
          departmentCode: 'URT',
          positionCode: 'CUSTOM-P',
          department: 'Yeni Bölüm',
          position: 'Depo Sorumlusu',
        },
      ]),
  });
  renderApp(`${path}?employeeId=7`, [Roles.HR]);
  const department = await screen.findByRole('combobox', { name: 'Department' });
  const position = screen.getByRole('combobox', { name: 'Position' });
  await user.selectOptions(department, '6');
  await user.selectOptions(position, '9');
  expect(within(department).getByRole('option', { name: 'DEP · Warehouse & Dispatch' })).toHaveValue('6');
  expect(within(position).getByRole('option', { name: 'POS-09 · Warehouse Supervisor' })).toHaveValue('9');
  expect(within(department).getByRole('option', { name: 'CUSTOM · Özel Ekip' })).toHaveValue('12');
  const table = await screen.findByRole('table', { name: 'Assignment history' });
  expect(within(table).getByRole('cell', { name: 'Warehouse & Dispatch' })).toBeInTheDocument();
  expect(within(table).getByRole('cell', { name: 'Depo Sorumlusu' })).toBeInTheDocument();
  expect(within(position).getByRole('option', { name: 'CUSTOM-P · Depo Sorumlusu' })).toHaveValue('15');
  expect(within(department).getByRole('option', { name: 'URT · Yeni Bölüm' })).toHaveValue('18');
  expect(within(table).getByRole('cell', { name: 'Yeni Bölüm' })).toBeInTheDocument();
  try {
    await act(async () => i18n.changeLanguage('tr'));
    expect(within(department).getByRole('option', { name: 'DEP · Depo ve Sevkiyat' })).toHaveValue('6');
    expect(within(position).getByRole('option', { name: 'POS-09 · Depo Sorumlusu' })).toHaveValue('9');
    expect(department).toHaveValue('6');
    expect(position).toHaveValue('9');
    expect(within(table).getByRole('cell', { name: 'Depo ve Sevkiyat' })).toBeInTheDocument();
    expect(within(table).getByRole('cell', { name: 'Yeni Bölüm' })).toBeInTheDocument();
    expect(api.writes()).toEqual([]);
  } finally {
    await act(async () => i18n.changeLanguage('en'));
  }
});

it('redirects the retired assignments bookmark to the shared page without writing', async () => {
  const api = fakeApi({ 'GET /api/hr/assignments/options': () => json(200, { historyEmployees: employees }) });
  const { router } = renderApp('/hr/assignments', [Roles.HR]);
  await screen.findByRole('heading', { name: 'Assignment history' });
  expect(router.state.location.pathname).toBe('/hr/assignment-history');
  expect(api.writes()).toEqual([]);
});

it('keeps the assignment draft on a failed focus read, blocks stale writes, and restores the same draft after Retry', async () => {
  const user = userEvent.setup();
  let fail = false;
  const api = fakeApi({
    'GET /api/hr/assignments/options': (call) =>
      fail && !call.query.get('startsOn')
        ? problem(503, 'server_error', 'Options temporarily unavailable')
        : json(200, fullOptions),
    'GET /api/hr/assignments/history/7': () => json(200, []),
  });
  renderApp(`${path}?employeeId=7`, [Roles.HR]);
  const department = await screen.findByRole('combobox', { name: 'Department' });
  const position = screen.getByRole('combobox', { name: 'Position' });
  const supervisor = screen.getByRole('combobox', { name: 'Supervisor' });
  await user.selectOptions(department, '1');
  await user.selectOptions(position, '4');
  await waitFor(() => expect(supervisor).toBeEnabled());
  await user.selectOptions(supervisor, 'none');
  const save = screen.getByRole('button', { name: 'Save assignment' });
  expect(save).toBeEnabled();
  try {
    fail = true;
    act(() => {
      focusManager.setFocused(false);
      focusManager.setFocused(true);
    });
    expect(await screen.findByText('Options temporarily unavailable')).toBeInTheDocument();
    expect(screen.getByRole('combobox', { name: 'Department' })).toBe(department);
    expect(department).toHaveValue('1');
    expect(position).toHaveValue('4');
    expect(supervisor).toHaveValue('none');
    expect(save).toBeDisabled();
    await user.click(save);
    expect(api.writes()).toHaveLength(0);
    fail = false;
    await user.click(screen.getByRole('button', { name: 'Retry' }));
    await waitFor(() => expect(save).toBeEnabled());
    expect(department).toHaveValue('1');
    expect(position).toHaveValue('4');
    expect(supervisor).toHaveValue('none');
    expect(api.writes()).toHaveLength(0);
  } finally {
    focusManager.setFocused(undefined);
  }
});

it('shows an initial options failure and Retry without rendering unavailable assignment data', async () => {
  const api = fakeApi({
    'GET /api/hr/assignments/options': [
      problem(503, 'server_error', 'Options temporarily unavailable'),
      json(200, fullOptions),
    ],
  });
  renderApp(path, [Roles.HR]);
  expect(await screen.findByText('Options temporarily unavailable')).toBeInTheDocument();
  expect(screen.queryByRole('combobox', { name: 'Employee' })).not.toBeInTheDocument();
  await userEvent.setup().click(screen.getByRole('button', { name: 'Retry' }));
  expect(await screen.findByRole('combobox', { name: 'Employee' })).toBeInTheDocument();
  expect(api.writes()).toHaveLength(0);
});

it('does not expose cached assignment choices after an authorization refusal', async () => {
  let refused = false;
  const api = fakeApi({
    'GET /api/hr/assignments/options': (call) =>
      refused && !call.query.get('startsOn') ? problem(403, 'forbidden', 'Options refused') : json(200, fullOptions),
    'GET /api/hr/assignments/history/7': () => json(200, []),
  });
  renderApp(`${path}?employeeId=7`, [Roles.HR]);
  expect(await screen.findByRole('combobox', { name: 'Department' })).toBeInTheDocument();
  try {
    refused = true;
    act(() => {
      focusManager.setFocused(false);
      focusManager.setFocused(true);
    });
    expect(await screen.findByText('Options refused')).toBeInTheDocument();
    expect(screen.queryByRole('combobox', { name: 'Department' })).not.toBeInTheDocument();
    expect(screen.queryByRole('combobox', { name: 'Employee' })).not.toBeInTheDocument();
    expect(api.writes()).toHaveLength(0);
  } finally {
    focusManager.setFocused(undefined);
  }
});
