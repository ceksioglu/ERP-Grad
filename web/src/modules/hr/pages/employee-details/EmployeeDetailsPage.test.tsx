import { act, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { expect, it } from 'vitest';
import { sessionStore } from '@/shared/api/session-store';
import { Roles } from '@/shared/roles';
import { fakeApi, json } from '@/test/fake-api';
import { renderApp } from '@/test/render';

const path = '/hr/employee-details';
const writePath = 'PUT /api/hr/employees/{employeeId}/details';
const person = {
  employeeId: 17,
  employeeNo: 'E-0017',
  firstName: 'Wrong',
  lastName: 'Name',
  email: null,
  phone: null,
  isActive: false,
};

async function selectEmployee() {
  const user = userEvent.setup();
  await user.type(screen.getByLabelText('Employee number or name'), 'E-0017');
  await user.click(screen.getByRole('button', { name: 'Find employee' }));
  await user.click(await screen.findByRole('button', { name: /E-0017/ }));
  await screen.findByText('Inactive employee');
  return user;
}

it('edits only contact details for the selected employee and does not persist the input', async () => {
  const server = fakeApi({
    'GET /api/employees': () => json(200, { items: [person], page: 1, pageSize: 25, total: 1 }),
    'GET /api/employees/{id}': () => json(200, person),
    [writePath]: () => new Response(null, { status: 204 }),
  });
  renderApp(path, [Roles.HR]);
  const user = await selectEmployee();
  await user.clear(screen.getByLabelText('First name'));
  await user.type(screen.getByLabelText('First name'), 'Corrected');
  await user.type(screen.getByLabelText('Work email'), 'private-rectify@example.test');
  await user.click(screen.getByRole('button', { name: 'Save details' }));
  expect(await screen.findByText('Employee details saved.')).toBeInTheDocument();
  expect(server.writes()).toHaveLength(1);
  expect(server.writes()[0]?.path).toBe('/api/hr/employees/17/details');
  expect(server.writes()[0]?.body).toEqual({
    expected: { firstName: 'Wrong', lastName: 'Name', email: null, phone: null },
    firstName: 'Corrected',
    lastName: 'Name',
    email: 'private-rectify@example.test',
    phone: null,
  });
  expect(JSON.stringify({ ...sessionStorage, ...localStorage })).not.toContain('private-rectify@example.test');
  await user.click(screen.getByRole('button', { name: 'Reload employee details' }));
  expect(await screen.findByDisplayValue('Wrong')).toBeInTheDocument();
  expect(server.writes()).toHaveLength(1);
});

it('requires readback after an uncertain save, never automatically sends the details again', async () => {
  const server = fakeApi({
    'GET /api/employees': () => json(200, { items: [person], page: 1, pageSize: 25, total: 1 }),
    'GET /api/employees/{id}': () => json(200, person),
    [writePath]: () => json(503, {}),
  });
  renderApp(path, [Roles.HR]);
  const user = await selectEmployee();
  await user.click(screen.getByRole('button', { name: 'Save details' }));
  expect(await screen.findByText(/change could not be confirmed/)).toBeInTheDocument();
  expect(screen.getByRole('button', { name: 'Save details' })).toBeDisabled();
  await user.click(screen.getByRole('button', { name: 'Reload employee details' }));
  expect(await screen.findByDisplayValue('Wrong')).toBeInTheDocument();
  expect(server.writes()).toHaveLength(1);
});

it('does not query or edit employee details on the HR route as Sales', async () => {
  const server = fakeApi({});
  renderApp(path, [Roles.Sales]);
  expect(screen.queryByText('Employee details')).not.toBeInTheDocument();
  expect(server.to('GET', '/api/employees')).toHaveLength(0);
  expect(server.writes()).toHaveLength(0);
});

it('rejects the prior session’s late save response and never retries or refreshes for a replacement session', async () => {
  let reply!: (response: Response) => void;
  const deferred = new Promise<Response>((resolve) => {
    reply = resolve;
  });
  const server = fakeApi({
    'GET /api/employees': () => json(200, { items: [person], page: 1, pageSize: 25, total: 1 }),
    'GET /api/employees/{id}': () => json(200, person),
    [writePath]: () => deferred,
  });
  renderApp(path, [Roles.HR]);
  const user = await selectEmployee();
  await user.click(screen.getByRole('button', { name: 'Save details' }));
  expect(server.writes()).toHaveLength(1);
  sessionStore.clear();
  sessionStore.save({ accessToken: 'replacement-session', expiresAt: '2099-01-01T00:00:00Z' });
  await act(async () => {
    reply(new Response(null, { status: 204 }));
    await deferred;
  });
  expect(screen.queryByText('Employee details saved.')).not.toBeInTheDocument();
  expect(server.to('GET', '/api/employees/17')).toHaveLength(1);
  expect(server.writes()).toHaveLength(1);
});

it('requires fresh details after the API reports a concurrent edit', async () => {
  const server = fakeApi({
    'GET /api/employees': () => json(200, { items: [person], page: 1, pageSize: 25, total: 1 }),
    'GET /api/employees/{id}': () => json(200, person),
    [writePath]: () => json(409, { code: 'employee_details_changed', title: 'Employee details changed.' }),
  });
  renderApp(path, [Roles.HR]);
  const user = await selectEmployee();
  await user.click(screen.getByRole('button', { name: 'Save details' }));
  await screen.findByText('Employee details changed.');
  expect(screen.getByRole('button', { name: 'Save details' })).toBeDisabled();
  await user.click(screen.getByRole('button', { name: 'Reload employee details' }));
  expect(await screen.findByDisplayValue('Wrong')).toBeInTheDocument();
  expect(server.writes()).toHaveLength(1);
});

it('reports a first 403 as a definite refusal and does not lose the edited value or resend', async () => {
  const server = fakeApi({
    'GET /api/employees': () => json(200, { items: [person], page: 1, pageSize: 25, total: 1 }),
    'GET /api/employees/{id}': () => json(200, person),
    [writePath]: () => json(403, {}),
  });
  renderApp(path, [Roles.HR]);
  const user = await selectEmployee();
  await user.clear(screen.getByLabelText('First name'));
  await user.type(screen.getByLabelText('First name'), 'Corrected');
  await user.click(screen.getByRole('button', { name: 'Save details' }));
  expect(await screen.findByText(/nothing was saved/i)).toBeInTheDocument();
  expect(screen.queryByText(/change could not be confirmed/)).not.toBeInTheDocument();
  expect(screen.getByLabelText('First name')).toHaveValue('Corrected');
  expect(screen.getByLabelText('First name')).toBeEnabled();
  expect(server.writes()).toHaveLength(1);
});

it('cancels a dirty reload without a read or write, then deliberately reloads the fresh concurrency snapshot', async () => {
  let current = person;
  const server = fakeApi({
    'GET /api/employees': () => json(200, { items: [person], page: 1, pageSize: 25, total: 1 }),
    'GET /api/employees/{id}': () => json(200, current),
    [writePath]: () => new Response(null, { status: 204 }),
  });
  renderApp(path, [Roles.HR]);
  const user = await selectEmployee();
  await user.type(screen.getByLabelText('Work email'), 'unsaved@example.test');
  await user.click(screen.getByRole('button', { name: 'Reload employee details' }));
  let dialog = screen.getByRole('dialog', { name: 'Discard changes and reload?' });
  await user.click(within(dialog).getByRole('button', { name: 'Cancel' }));
  expect(screen.getByLabelText('Work email')).toHaveValue('unsaved@example.test');
  expect(server.to('GET', '/api/employees/17')).toHaveLength(1);
  expect(server.writes()).toHaveLength(0);

  current = { ...person, firstName: 'Updated' };
  await user.click(screen.getByRole('button', { name: 'Reload employee details' }));
  dialog = screen.getByRole('dialog', { name: 'Discard changes and reload?' });
  await user.click(within(dialog).getByRole('button', { name: 'Discard and reload' }));
  expect(await screen.findByDisplayValue('Updated')).toBeInTheDocument();
  expect(screen.getByLabelText('Work email')).toHaveValue('');
  expect(server.writes()).toHaveLength(0);
  await user.type(screen.getByLabelText('Work email'), 'verified@example.test');
  await user.click(screen.getByRole('button', { name: 'Save details' }));
  await screen.findByText('Employee details saved.');
  expect(server.writes()[0]?.body).toMatchObject({
    expected: { firstName: 'Updated', lastName: 'Name', email: null, phone: null },
    email: 'verified@example.test',
  });
});

it.each(['button', 'Enter'])(
  'asks before Find with unsaved details via %s without a new read on Cancel',
  async (via) => {
    const second = { ...person, employeeId: 18, employeeNo: 'E-0018', firstName: 'Different' };
    const server = fakeApi({
      'GET /api/employees': ({ query }) => {
        const match = query.get('search') === 'E-0018' ? second : person;
        return json(200, { items: [match], page: 1, pageSize: 25, total: 1 });
      },
      'GET /api/employees/{id}': () => json(200, person),
    });
    renderApp(path, [Roles.HR]);
    const user = await selectEmployee();
    await user.clear(screen.getByLabelText('First name'));
    await user.type(screen.getByLabelText('First name'), 'Unsaved');
    const field = screen.getByLabelText('Employee number or name');
    await user.clear(field);
    await user.type(field, 'E-0018');
    const find = () =>
      via === 'Enter' ? user.type(field, '{enter}') : user.click(screen.getByRole('button', { name: 'Find employee' }));
    await find();
    const dialog = screen.getByRole('dialog', { name: 'Discard unsaved details?' });
    expect(server.to('GET', '/api/employees')).toHaveLength(1);
    await user.click(within(dialog).getByRole('button', { name: 'Cancel' }));
    expect(screen.getByLabelText('First name')).toHaveValue('Unsaved');
    expect(server.to('GET', '/api/employees')).toHaveLength(1);
    expect(server.writes()).toHaveLength(0);
    await find();
    await user.click(screen.getByRole('button', { name: 'Discard and find employee' }));
    expect(await screen.findByRole('button', { name: /E-0018/ })).toBeInTheDocument();
    expect(screen.queryByDisplayValue('Unsaved')).not.toBeInTheDocument();
    expect(server.to('GET', '/api/employees')).toHaveLength(2);
    expect(server.writes()).toHaveLength(0);
  },
);

it('blocks Find during an in-flight edit and until uncertain save readback', async () => {
  let reply!: (response: Response) => void;
  const response = new Promise<Response>((resolve) => {
    reply = resolve;
  });
  const server = fakeApi({
    'GET /api/employees': () => json(200, { items: [person], page: 1, pageSize: 25, total: 1 }),
    'GET /api/employees/{id}': () => json(200, person),
    [writePath]: () => response,
  });
  renderApp(path, [Roles.HR]);
  const user = await selectEmployee();
  await user.click(screen.getByRole('button', { name: 'Save details' }));
  const find = screen.getByRole('button', { name: 'Find employee' });
  expect(find).toBeDisabled();
  const field = screen.getByLabelText('Employee number or name');
  await user.clear(field);
  await user.type(field, 'E-0018{enter}');
  expect(server.to('GET', '/api/employees')).toHaveLength(1);
  await act(async () => reply(json(503, {})));
  expect(await screen.findByText(/change could not be confirmed/)).toBeInTheDocument();
  expect(find).toBeDisabled();
  await user.click(screen.getByRole('button', { name: 'Reload employee details' }));
  await screen.findByDisplayValue('Wrong');
  expect(find).toBeEnabled();
  expect(server.writes()).toHaveLength(1);
});
