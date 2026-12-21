import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { pendingSaves } from '@/shared/api/pending';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page, problem, type Reply } from '@/test/fake-api';
import { renderApp } from '@/test/render';

// The example screen's tests: what the screen does, with the API's answers faked. The API's rules have their own
// tests in tests/Erp.IntegrationTests.

const cutting = {
  workCenterId: 1,
  workCenterCode: 'WC-KESIM',
  workCenterName: 'Cutting',
  departmentId: 3,
  departmentCode: 'PRD',
  departmentName: 'Production',
  capacityHoursPerDay: 7.5,
  hourlyRate: 1250,
  isActive: true,
};
const painting = {
  ...cutting,
  workCenterId: 2,
  workCenterCode: 'WC-BOYA',
  workCenterName: 'Painting',
  departmentId: 4,
};
const departments = page([
  { departmentId: 3, departmentCode: 'PRD', departmentName: 'Production' },
  { departmentId: 4, departmentCode: 'PNT', departmentName: 'Paint shop' },
]);
const list = '/manufacturing/work-centers';

describe('the work centre list', () => {
  it("shows each work centre with its numbers in the user's language", async () => {
    const server = fakeApi({
      'GET /api/work-centers': () => json(200, page([cutting])),
      'GET /api/departments': () => json(200, departments),
    });
    renderApp(list, [Roles.Production]);

    const row = (await screen.findByRole('link', { name: 'WC-KESIM' })).closest('tr')!;
    expect(within(row).getByText('Cutting')).toBeInTheDocument();
    expect(within(row).getByText('PRD – Production')).toBeInTheDocument();
    expect(within(row).getByText('7.5')).toBeInTheDocument();
    expect(within(row).getByText('₺1,250.00')).toBeInTheDocument();
    expect(within(row).getByText('Active')).toBeInTheDocument();
    expect(Object.fromEntries(server.to('GET', '/api/work-centers')[0]!.query)).toEqual({
      includeInactive: 'false',
      page: '1',
      pageSize: '50',
    });
  });

  it('keeps its filters in the address and asks the API for them', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'GET /api/work-centers': () => json(200, page([cutting])),
      'GET /api/departments': () => json(200, departments),
    });
    const { router } = renderApp(list, [Roles.Production]);
    await screen.findByRole('link', { name: 'WC-KESIM' });

    await user.selectOptions(screen.getByLabelText('Department'), 'PRD – Production');
    await user.click(screen.getByLabelText('Show retired work centres'));

    await waitFor(() => expect(server.to('GET', '/api/work-centers')).toHaveLength(3));
    expect(server.to('GET', '/api/work-centers')[2]!.query.toString()).toBe(
      'departmentId=3&includeInactive=true&page=1&pageSize=50',
    );
    expect(router.state.location.search).toBe('?departmentId=3&includeInactive=true');
  });

  it('opens with the filters from the address', async () => {
    const server = fakeApi({
      'GET /api/work-centers': () => json(200, page([cutting], 120, 2)),
      'GET /api/departments': () => json(200, departments),
    });
    renderApp(`${list}?departmentId=4&page=2`, [Roles.Production]);

    expect(await screen.findByText('51–100 of 120')).toBeInTheDocument();
    expect(server.to('GET', '/api/work-centers')[0]!.query.get('departmentId')).toBe('4');
    expect(server.to('GET', '/api/work-centers')[0]!.query.get('page')).toBe('2');
  });

  it('shows the empty state', async () => {
    fakeApi({
      'GET /api/work-centers': () => json(200, page([])),
      'GET /api/departments': () => json(200, departments),
    });
    renderApp(list, [Roles.Production]);

    expect(await screen.findByText('No work centres yet.')).toBeInTheDocument();
  });

  it('shows the error state, and Retry reads again', async () => {
    const user = userEvent.setup();
    fakeApi({
      'GET /api/work-centers': [
        problem(503, 'unavailable', 'The database is not available.'),
        json(200, page([cutting])),
      ],
      'GET /api/departments': () => json(200, departments),
    });
    renderApp(list, [Roles.Production]);

    expect(await screen.findByText('The database is not available.')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Retry' }));

    expect(await screen.findByRole('link', { name: 'WC-KESIM' })).toBeInTheDocument();
  });

  it('ignores a slow answer for an earlier filter', async () => {
    const user = userEvent.setup();
    let answerFirst!: (reply: Response) => void;
    const first = new Promise<Reply>((resolve) => (answerFirst = resolve));
    fakeApi({
      'GET /api/work-centers': (call) => (call.query.has('departmentId') ? json(200, page([painting])) : first),
      'GET /api/departments': () => json(200, departments),
    });
    renderApp(list, [Roles.Production]);

    await screen.findByRole('option', { name: 'PNT – Paint shop' });
    await user.selectOptions(screen.getByLabelText('Department'), 'PNT – Paint shop');
    expect(await screen.findByRole('link', { name: 'WC-BOYA' })).toBeInTheDocument();
    answerFirst(json(200, page([cutting])));

    await new Promise((settle) => setTimeout(settle, 20));
    expect(screen.queryByRole('link', { name: 'WC-KESIM' })).not.toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'WC-BOYA' })).toBeInTheDocument();
  });
});

describe('a new work centre', () => {
  it('sends the values typed, reading a decimal comma, and opens the new work centre', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'GET /api/departments': () => json(200, departments),
      'POST /api/work-centers': () => json(201, { ...cutting, workCenterId: 9 }),
      'GET /api/work-centers/{id}': () => json(200, { ...cutting, workCenterId: 9 }),
    });
    const { router } = renderApp(`${list}/new`, [Roles.Production]);

    await user.type(await screen.findByLabelText('Code'), 'WC-KESIM');
    await user.type(screen.getByLabelText('Name'), 'Cutting');
    await user.selectOptions(screen.getByLabelText('Department'), 'PRD – Production');
    await user.type(screen.getByLabelText('Capacity (hours a day)'), '7,5');
    await user.click(screen.getByRole('button', { name: 'Add work centre' }));

    await waitFor(() => expect(router.state.location.pathname).toBe(`${list}/9`));
    const [post] = server.writes();
    expect(post!.body).toEqual({
      workCenterCode: 'WC-KESIM',
      workCenterName: 'Cutting',
      departmentId: 3,
      capacityHoursPerDay: 7.5,
      hourlyRate: null,
    });
    expect(post!.headers.get('Idempotency-Key')).toBeTruthy();
  });

  it("checks what can't be sent, and sends nothing", async () => {
    const user = userEvent.setup();
    const server = fakeApi({ 'GET /api/departments': () => json(200, departments) });
    renderApp(`${list}/new`, [Roles.Production]);

    await user.type(await screen.findByLabelText('Capacity (hours a day)'), 'eight');
    await user.click(screen.getByRole('button', { name: 'Add work centre' }));

    expect(screen.getByLabelText('Capacity (hours a day)')).toHaveAccessibleDescription('Enter a number.');
    expect(screen.getByLabelText('Code')).toHaveAccessibleDescription(/Fill this in\./);
    expect(server.writes()).toEqual([]);
  });

  it("shows the API's messages, each next to its field", async () => {
    const user = userEvent.setup();
    fakeApi({
      'GET /api/departments': () => json(200, departments),
      'POST /api/work-centers': () =>
        problem(400, 'invalid_request', 'Some values are invalid.', {
          workCenterCode: ['The code is already taken.'],
        }),
    });
    renderApp(`${list}/new`, [Roles.Production]);

    await user.type(await screen.findByLabelText('Code'), 'WC-KESIM');
    await user.type(screen.getByLabelText('Name'), 'Cutting');
    await user.selectOptions(screen.getByLabelText('Department'), 'PRD – Production');
    await user.type(screen.getByLabelText('Capacity (hours a day)'), '8');
    await user.click(screen.getByRole('button', { name: 'Add work centre' }));

    expect(await screen.findByText('Some values are invalid.')).toBeInTheDocument();
    expect(screen.getByLabelText('Code')).toHaveAccessibleDescription(/The code is already taken\./);
    expect(screen.getByLabelText('Code')).toBeEnabled();
  });

  it('comes back after a reload with the values being sent, locked, and Retry', async () => {
    pendingSaves.write(7, 'manufacturing.work-center.new', {
      key: '6f1c1a7e-0c0e-4a3e-9d6f-2b1d7c9e4a10',
      startedAt: '2026-12-17T10:00:00Z',
      request: {
        method: 'post',
        path: '/api/work-centers',
        body: {
          workCenterCode: 'WC-KESIM',
          workCenterName: 'Cutting',
          departmentId: 3,
          capacityHoursPerDay: 7.5,
          hourlyRate: null,
        },
      },
    });
    const server = fakeApi({
      'GET /api/departments': () => json(200, departments),
      'POST /api/work-centers': () => json(201, { ...cutting, workCenterId: 9 }),
      'GET /api/work-centers/{id}': () => json(200, { ...cutting, workCenterId: 9 }),
    });
    const user = userEvent.setup();
    renderApp(`${list}/new`, [Roles.Production]);

    expect(await screen.findByLabelText('Code')).toHaveValue('WC-KESIM');
    expect(screen.getByLabelText('Capacity (hours a day)')).toHaveValue('7.5');
    expect(screen.getByLabelText('Code')).toBeDisabled();
    await user.click(screen.getByRole('button', { name: 'Retry' }));

    await waitFor(() => expect(server.writes()).toHaveLength(1));
    expect(server.writes()[0]!.headers.get('Idempotency-Key')).toBe('6f1c1a7e-0c0e-4a3e-9d6f-2b1d7c9e4a10');
  });
});

describe('one work centre', () => {
  it('asks before retiring it, then retires it with a key', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'GET /api/departments': () => json(200, departments),
      'GET /api/work-centers/{id}': [json(200, cutting), json(200, { ...cutting, isActive: false })],
      'POST /api/work-centers/{id}/deactivate': () => json(200, { ...cutting, isActive: false }),
    });
    renderApp(`${list}/1`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Retire' }));
    await user.click(
      within(screen.getByRole('dialog', { name: 'Retire WC-KESIM?' })).getByRole('button', { name: 'Cancel' }),
    );
    expect(server.writes()).toEqual([]);

    await user.click(screen.getByRole('button', { name: 'Retire' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Retire' }));

    expect(await screen.findByRole('button', { name: 'Bring back into use' })).toBeInTheDocument();
    const [post] = server.writes();
    expect(post!.path).toBe('/api/work-centers/1/deactivate');
    expect(post!.headers.get('Idempotency-Key')).toBeTruthy();
  });

  it('saves changes with PUT', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'GET /api/departments': () => json(200, departments),
      'GET /api/work-centers/{id}': () => json(200, cutting),
      'PUT /api/work-centers/{id}': () => json(200, { ...cutting, workCenterName: 'Cutting room' }),
    });
    renderApp(`${list}/1`, [Roles.Production]);

    const name = await screen.findByLabelText('Name');
    await user.clear(name);
    await user.type(name, 'Cutting room');
    await user.click(screen.getByRole('button', { name: 'Save' }));

    expect(await screen.findByText('Saved.')).toBeInTheDocument();
    expect(server.writes()[0]!.body).toMatchObject({ workCenterName: 'Cutting room', capacityHoursPerDay: 7.5 });
  });
});

describe('numbers and the language switch', () => {
  it('sends what was typed in English after switching to Turkish, not a thousand times more', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'GET /api/departments': () => json(200, departments),
      'POST /api/work-centers': () => json(201, { ...cutting, workCenterId: 9 }),
      'GET /api/work-centers/{id}': () => json(200, { ...cutting, workCenterId: 9 }),
    });
    renderApp(`${list}/new`, [Roles.Production]);

    await user.type(await screen.findByLabelText('Code'), 'WC-KESIM');
    await user.type(screen.getByLabelText('Name'), 'Cutting');
    await user.selectOptions(screen.getByLabelText('Department'), 'PRD – Production');
    await user.type(screen.getByLabelText('Capacity (hours a day)'), '1.125');
    await user.type(screen.getByLabelText(/Hourly rate/), '1,250');
    expect(screen.getByText('Saved as 1 250')).toBeInTheDocument();

    await user.selectOptions(screen.getByLabelText('Language'), 'Türkçe');
    const capacity = await screen.findByLabelText('Kapasite (günde saat)');
    await waitFor(() => expect(capacity).toHaveValue('1,125'));
    expect(screen.getByLabelText(/Saatlik ücret/)).toHaveValue('1250');
    await user.click(screen.getByRole('button', { name: 'İş merkezini ekle' }));

    await waitFor(() => expect(server.writes()).toHaveLength(1));
    expect(server.writes()[0]!.body).toMatchObject({ capacityHoursPerDay: 1.125, hourlyRate: 1250 });
  });

  it('keeps a prefilled value when the language changes before saving', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'GET /api/departments': () => json(200, departments),
      'GET /api/work-centers/{id}': () => json(200, { ...cutting, capacityHoursPerDay: 7.125 }),
      'PUT /api/work-centers/{id}': () => json(200, cutting),
    });
    renderApp(`${list}/1`, [Roles.Production]);

    expect(await screen.findByLabelText('Capacity (hours a day)')).toHaveValue('7.125');
    await user.selectOptions(screen.getByLabelText('Language'), 'Türkçe');
    await waitFor(() => expect(screen.getByLabelText('Kapasite (günde saat)')).toHaveValue('7,125'));
    await user.click(screen.getByRole('button', { name: 'Kaydet' }));

    await waitFor(() => expect(server.writes()).toHaveLength(1));
    expect(server.writes()[0]!.body).toMatchObject({ capacityHoursPerDay: 7.125 });
  });

  it('shows a number typed with a separator as it will be saved', async () => {
    const user = userEvent.setup();
    fakeApi({ 'GET /api/departments': () => json(200, departments) });
    renderApp(`${list}/new`, [Roles.Production]);

    const capacity = await screen.findByLabelText('Capacity (hours a day)');
    await user.type(capacity, '7');
    expect(screen.queryByText(/^Saved as/)).not.toBeInTheDocument();
    // The page's texts match with spaces normalized; the narrow space itself is checked in format.test.ts.
    await user.type(capacity, ',500');
    expect(screen.getByText('Saved as 7 500')).toBeInTheDocument();
  });
});

describe('for Sales, who can read but not write', () => {
  it('shows the list without "New work centre"', async () => {
    fakeApi({
      'GET /api/work-centers': () => json(200, page([cutting])),
      'GET /api/departments': () => json(200, departments),
    });
    renderApp(list, [Roles.Sales]);

    expect(await screen.findByRole('link', { name: 'WC-KESIM' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'New work centre' })).not.toBeInTheDocument();
  });

  it('shows a work centre with no form and no Retire', async () => {
    fakeApi({
      'GET /api/departments': () => json(200, departments),
      'GET /api/work-centers/{id}': () => json(200, cutting),
    });
    renderApp(`${list}/1`, [Roles.Sales]);

    expect(await screen.findByText('₺1,250.00')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Retire' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Save' })).not.toBeInTheDocument();
    expect(screen.queryByLabelText('Name')).not.toBeInTheDocument();
  });

  it('does not see Production in the menu', async () => {
    fakeApi({});
    renderApp('/', [Roles.Sales]);

    expect(await screen.findByRole('heading', { name: 'Welcome, Test User 7' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Work centres' })).not.toBeInTheDocument();
  });
});
