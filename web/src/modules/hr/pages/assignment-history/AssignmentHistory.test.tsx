import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { expect, it } from 'vitest';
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
