import { focusManager } from '@tanstack/react-query';
import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router';
import { expect, it } from 'vitest';
import { setLanguage } from '@/shared/i18n';
import { Roles, type Role } from '@/shared/roles';
import { fakeApi, json, page, problem } from '@/test/fake-api';
import { providers, signedIn, testQueryClient, testUser } from '@/test/render';
import { EmploymentStatusPage } from './EmploymentStatusPage';

const historyPath = '/api/hr/employments/9/history';
const eventsPath = '/api/hr/employments/9/status-history';
const statusPath = '/api/hr/employments/9/status';
const options = {
  today: '2026-12-22',
  employees: [],
  historyEmployees: [{ id: 9, code: 'E-0009', label: 'Test Employee' }],
  departments: [],
  positions: [],
  supervisors: [],
};
const open = {
  employmentId: 19,
  hiredOn: '2026-12-01',
  leftOn: null,
  status: 'ACTIVE',
  statusLabel: 'Active',
  statusEventId: 0,
};
const generic = {
  'GET /api/hr/assignments/options': () => json(200, options),
  ['GET ' + historyPath]: () => json(200, [open]),
  ['GET ' + eventsPath]: () => json(200, page([])),
};

function show(role: Role = Roles.HR) {
  const client = testQueryClient();
  const Providers = providers(signedIn(testUser([role])), client);
  const view = render(
    <Providers>
      <MemoryRouter>
        <EmploymentStatusPage />
      </MemoryRouter>
    </Providers>,
  );
  return { client, ...view };
}
async function select() {
  const user = userEvent.setup();
  await user.selectOptions(await screen.findByLabelText('Employee'), '9');
  return user;
}
const saveButton = () => screen.getByRole('button', { name: 'Save status change' });

it('updates leave then returns the same period, and updates the immutable event timeline', async () => {
  let period = open;
  let entries: {
    statusEventId: number;
    employmentId: number;
    previousStatus: string;
    newStatus: string;
    actorEmployeeNo: string;
  }[] = [];
  const mock = fakeApi({
    ...generic,
    ['GET ' + historyPath]: () => json(200, [period]),
    ['GET ' + eventsPath]: () => json(200, page(entries)),
    ['POST ' + statusPath]: ({ body }) => {
      const desired = (body as { status: string }).status;
      const previous = period.status;
      period = {
        ...period,
        status: desired,
        statusLabel: desired === 'ACTIVE' ? 'Active' : 'On leave',
        statusEventId: period.statusEventId + 1,
      };
      entries = [
        {
          statusEventId: period.statusEventId,
          employmentId: 19,
          previousStatus: previous,
          newStatus: desired,
          actorEmployeeNo: 'E-0007',
        },
        ...entries,
      ];
      return json(200, period);
    },
  });
  show();
  const user = await select();
  await user.selectOptions(await screen.findByLabelText('New status'), 'ON_LEAVE');
  await user.click(saveButton());
  await waitFor(() => expect(screen.getByText(/Employment #19 · On leave/)).toBeInTheDocument());
  expect(screen.queryByRole('option', { name: 'Suspend' })).not.toBeInTheDocument();
  await user.selectOptions(screen.getByLabelText('New status'), 'ACTIVE');
  await user.click(saveButton());
  await waitFor(() => expect(screen.getByText(/Employment #19 · Active/)).toBeInTheDocument());
  expect(mock.writes().map((call) => call.body)).toEqual([
    { status: 'ON_LEAVE', expectedEmploymentId: 19, expectedStatus: 'ACTIVE', expectedStatusEventId: 0 },
    { status: 'ACTIVE', expectedEmploymentId: 19, expectedStatus: 'ON_LEAVE', expectedStatusEventId: 1 },
  ]);
  expect(await screen.findAllByText('E-0007')).toHaveLength(2);
});

it('locks fresh writes while rereading and discards a stale status event even when status and period match', async () => {
  let readCount = 0;
  let release!: (r: Response) => void;
  const held = new Promise<Response>((resolve) => {
    release = resolve;
  });
  const mock = fakeApi({ ...generic, ['GET ' + historyPath]: () => (readCount++ === 0 ? json(200, [open]) : held) });
  const { client } = show();
  const user = await select();
  await user.selectOptions(await screen.findByLabelText('New status'), 'SUSPENDED');
  expect(saveButton()).toBeEnabled();
  act(() => {
    void client.refetchQueries({ queryKey: ['hr', 'employment', 'history', 9] });
  });
  await waitFor(() => expect(saveButton()).toBeDisabled());
  await user.click(saveButton());
  await act(async () => release(json(200, [{ ...open, statusEventId: 3 }])));
  expect(await screen.findByText(/employment changed/i)).toBeInTheDocument();
  expect(saveButton()).toBeDisabled();
  expect(mock.writes()).toHaveLength(0);
});

it('preserves the exact suspension request and key on Retry after an ambiguous outcome', async () => {
  const mock = fakeApi({
    ...generic,
    ['POST ' + statusPath]: [
      problem(503, 'server_error', 'Unavailable'),
      json(200, { ...open, status: 'SUSPENDED', statusEventId: 7 }),
    ],
  });
  show();
  const user = await select();
  await user.selectOptions(await screen.findByLabelText('New status'), 'SUSPENDED');
  await user.click(saveButton());
  expect(await screen.findByText(/Waiting to confirm Suspended/)).toBeInTheDocument();
  const retry = await screen.findByRole('button', { name: 'Retry' });
  expect(screen.getByLabelText('Employee')).toBeDisabled();
  await user.click(retry);
  await waitFor(() => expect(mock.writes()).toHaveLength(2));
  expect(mock.writes()[1]?.body).toEqual(mock.writes()[0]?.body);
  expect(mock.writes()[1]?.headers.get('Idempotency-Key')).toBe(mock.writes()[0]?.headers.get('Idempotency-Key'));
});

it('never accesses HR data for a Sales-only user', async () => {
  const mock = fakeApi({});
  show(Roles.Sales);
  await waitFor(() => expect(screen.queryByText('Employment status')).not.toBeInTheDocument());
  expect(mock.calls).toHaveLength(0);
});

it('shows both historical and current periods in either language, with no additional writes', async () => {
  const closed = {
    ...open,
    employmentId: 18,
    hiredOn: '2025-02-01',
    leftOn: '2026-11-30',
    status: 'TERMINATED',
    leavingReason: 'RESIGNED',
  };
  const older = { ...closed, employmentId: 17, leavingReason: null };
  const mock = fakeApi({ ...generic, ['GET ' + historyPath]: () => json(200, [open, closed, older]) });
  show();
  await select();
  const table = await screen.findByRole('table', { name: 'Employment history' });
  expect(within(table).getByRole('row', { name: '19 Active Dec 1, 2026 Open —' })).toBeInTheDocument();
  expect(within(table).getByRole('columnheader', { name: 'Departure reason' })).toBeInTheDocument();
  expect(
    within(table).getByRole('row', { name: '18 Terminated Feb 1, 2025 Nov 30, 2026 Resigned' }),
  ).toBeInTheDocument();
  expect(within(table).getByRole('row', { name: '17 Terminated Feb 1, 2025 Nov 30, 2026 —' })).toBeInTheDocument();
  try {
    await act(async () => setLanguage('tr'));
    const translated = await screen.findByRole('table', { name: 'İstihdam geçmişi' });
    expect(within(translated).getByRole('row', { name: '19 Aktif 1 Ara 2026 Açık —' })).toBeInTheDocument();
    expect(
      within(translated).getByRole('row', { name: '18 İşten ayrıldı 1 Şub 2025 30 Kas 2026 İstifa' }),
    ).toBeInTheDocument();
    expect(mock.writes()).toHaveLength(0);
  } finally {
    await act(async () => setLanguage('en'));
  }
});

it('does not restore a previous employee history when their read finishes after switching selection', async () => {
  let release!: (r: Response) => void;
  const held = new Promise<Response>((resolve) => {
    release = resolve;
  });
  const mock = fakeApi({
    ...generic,
    'GET /api/hr/assignments/options': () =>
      json(200, {
        ...options,
        historyEmployees: [...options.historyEmployees, { id: 10, code: 'E-0010', label: 'Other Employee' }],
      }),
    ['GET ' + historyPath]: () => held,
    'GET /api/hr/employments/10/history': () => json(200, [{ ...open, employmentId: 20 }]),
    'GET /api/hr/employments/10/status-history': () => json(200, page([])),
  });
  show();
  const user = await select();
  await waitFor(() => expect(mock.calls.some((call) => call.path === historyPath)).toBe(true));
  await user.selectOptions(screen.getByLabelText('Employee'), '10');
  const table = await screen.findByRole('table', { name: 'Employment history' });
  expect(within(table).getByRole('row', { name: '20 Active Dec 1, 2026 Open —' })).toBeInTheDocument();
  await act(async () => release(json(200, [open])));
  expect(within(table).queryByText('19')).not.toBeInTheDocument();
  expect(mock.writes()).toHaveLength(0);
});

it('keeps the employee and status draft on a failed focus read and disables fresh save until Retry succeeds', async () => {
  let fail = false;
  const mock = fakeApi({
    ...generic,
    'GET /api/hr/assignments/options': () =>
      fail ? problem(503, 'server_error', 'Options temporarily unavailable') : json(200, options),
  });
  show();
  const user = await select();
  const employee = screen.getByLabelText('Employee');
  const action = await screen.findByLabelText('New status');
  await user.selectOptions(action, 'SUSPENDED');
  expect(saveButton()).toBeEnabled();
  try {
    fail = true;
    act(() => {
      focusManager.setFocused(false);
      focusManager.setFocused(true);
    });
    expect(await screen.findByText('Options temporarily unavailable')).toBeInTheDocument();
    expect(screen.getByLabelText('Employee')).toBe(employee);
    expect(employee).toHaveValue('9');
    expect(action).toHaveValue('SUSPENDED');
    expect(saveButton()).toBeDisabled();
    await user.click(saveButton());
    expect(mock.writes()).toHaveLength(0);
    fail = false;
    await user.click(screen.getByRole('button', { name: 'Retry' }));
    await waitFor(() => expect(saveButton()).toBeEnabled());
    expect(employee).toHaveValue('9');
    expect(action).toHaveValue('SUSPENDED');
    expect(mock.writes()).toHaveLength(0);
  } finally {
    focusManager.setFocused(undefined);
  }
});
