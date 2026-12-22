import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page, pageOf, problem, type Reply } from '@/test/fake-api';
import { renderApp } from '@/test/render';

// The production report screens, with the API's answers faked. The reports' SQL has its own tests in
// tests/Erp.IntegrationTests/Manufacturing (LateOrderReportTests, WeeklyProductionReportTests, ReceiptReportTests).

const items = page([
  { itemId: 30, itemCode: 'TBL-OAK', itemName: 'Oak table', unitCode: 'PIECE', unitLabel: 'pcs', isActive: true },
]);
const ayse = { employeeId: 2, employeeNo: 'E-0002', firstName: 'Ayşe', lastName: 'Yılmaz', isActive: true };
const pickers = {
  'GET /api/items': () => json(200, items),
  'GET /api/employees': () => json(200, page([ayse])),
  'GET /api/stock-locations': () =>
    json(200, page([{ locationId: 4, locationCode: 'FG-01', locationName: 'Finished goods', isActive: false }])),
};
const overdue = {
  kind: 'OVERDUE',
  kindLabel: 'Overdue',
  daysLate: 12,
  productionOrderId: 5,
  orderNo: 'UE-2026-0005',
  status: 'IN_PROGRESS',
  statusLabel: 'In progress',
  itemId: 30,
  itemCode: 'TBL-OAK',
  itemName: 'Oak table',
  unitCode: 'PIECE',
  unitLabel: 'pcs',
  plannedQuantity: 10,
  receivedQuantity: 4,
  plannedStartDate: '2026-11-20',
  plannedFinishDate: '2026-12-08',
  actualStartDate: '2026-11-21',
  actualFinishDate: null,
  responsibleId: 2,
  responsibleNo: 'E-0002',
  responsibleName: 'Ayşe Yılmaz',
};
const late = '/manufacturing/reports/late-orders';
const weekly = '/manufacturing/reports/weekly-production';
const receipts = '/manufacturing/reports/production-receipts';

/** The Monday of this week, worked out here apart from the screen's own code. */
function thisMonday(): string {
  const now = new Date();
  const day = new Date(Date.UTC(now.getFullYear(), now.getMonth(), now.getDate()));
  day.setUTCDate(day.getUTCDate() - ((day.getUTCDay() + 6) % 7));
  return day.toISOString().slice(0, 10);
}

describe('the reports', () => {
  it('are one menu entry for Production, listing the three reports', async () => {
    fakeApi({});
    renderApp('/manufacturing/reports', [Roles.Production]);

    expect(await screen.findByRole('link', { name: 'Reports' })).toHaveAttribute('href', '/manufacturing/reports');
    expect(screen.getByRole('link', { name: 'Late production orders' })).toHaveAttribute('href', `${late}`);
    expect(screen.getByRole('link', { name: 'Weekly production' })).toHaveAttribute('href', `${weekly}`);
    expect(screen.getByRole('link', { name: 'Production receipts' })).toHaveAttribute('href', `${receipts}`);
  });
});

describe('late production orders', () => {
  it('shows each late order with its kind, days late, order and who is responsible', async () => {
    fakeApi({ 'GET /api/production-orders/late': () => json(200, page([overdue])), ...pickers });
    renderApp(late, [Roles.Production]);

    const table = await screen.findByRole('table', { name: 'Late production orders' });
    const row = within(table).getByRole('link', { name: 'UE-2026-0005' }).closest('tr')!;
    expect(within(table).getByRole('link', { name: 'UE-2026-0005' })).toHaveAttribute(
      'href',
      '/manufacturing/orders/5',
    );
    expect(within(row).getByText('Overdue')).toBeInTheDocument();
    expect(within(row).getByText('12 days')).toBeInTheDocument();
    expect(within(row).getByText('Not yet')).toBeInTheDocument();
    expect(within(row).getByText('4 of 10 pcs')).toBeInTheDocument();
    expect(within(row).getByText('Ayşe Yılmaz (E-0002)')).toBeInTheDocument();
  });

  it('takes its filters from the address, sends them, and keeps a new one there', async () => {
    const user = userEvent.setup();
    const server = fakeApi({ 'GET /api/production-orders/late': () => json(200, page([overdue])), ...pickers });
    const { router } = renderApp(`${late}?kind=OVERDUE&from=2026-12-01`, [Roles.Production]);

    await screen.findByRole('link', { name: 'UE-2026-0005' });
    expect(server.to('GET', '/api/production-orders/late')[0]!.query.toString()).toBe(
      'kind=OVERDUE&from=2026-12-01&page=1&pageSize=50',
    );
    await user.selectOptions(
      screen.getByLabelText('Responsible'),
      await screen.findByRole('option', { name: 'Ayşe Yılmaz (E-0002)' }),
    );

    await waitFor(() =>
      expect(server.to('GET', '/api/production-orders/late').at(-1)!.query.get('responsibleEmployeeId')).toBe('2'),
    );
    expect(router.state.location.search).toBe('?kind=OVERDUE&from=2026-12-01&responsibleEmployeeId=2');
  });

  it("hides the old rows while a new filter's answer loads", async () => {
    const user = userEvent.setup();
    let answer: (reply: Response) => void = () => {};
    const slow = new Promise<Response>((resolve) => (answer = resolve));
    fakeApi({
      'GET /api/production-orders/late': (call): Reply | Promise<Reply> =>
        call.query.get('kind') === 'FINISHED_LATE' ? slow : json(200, page([overdue])),
      ...pickers,
    });
    renderApp(late, [Roles.Production]);

    await screen.findByRole('link', { name: 'UE-2026-0005' });
    await user.selectOptions(screen.getByLabelText('Kind'), 'Finished late');

    expect(await screen.findByText('Loading…')).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'UE-2026-0005' })).not.toBeInTheDocument();
    answer(json(200, page([])));
    expect(await screen.findByText('Nothing matches these filters.')).toBeInTheDocument();
  });

  it('shows the empty and the error state', async () => {
    fakeApi({ 'GET /api/production-orders/late': () => json(200, page([])), ...pickers });
    const empty = renderApp(late, [Roles.Production]);
    expect(await screen.findByText('No late production orders.')).toBeInTheDocument();
    empty.unmount();

    fakeApi({
      'GET /api/production-orders/late': () => problem(400, 'validation_failed', 'One or more fields are invalid.'),
      ...pickers,
    });
    renderApp(late, [Roles.Production]);
    expect(await screen.findByText('One or more fields are invalid.')).toBeInTheDocument();
  });
});

describe('weekly production', () => {
  const tables = {
    itemId: 30,
    itemCode: 'TBL-OAK',
    itemName: 'Oak table',
    unitCode: 'PIECE',
    unitLabel: 'pcs',
    ordersDue: 2,
    plannedQuantity: 10,
    receipts: 3,
    receivedQuantity: 7,
    difference: -3,
  };

  it("opens this week, and shows planned against received with the difference's sign", async () => {
    const server = fakeApi({ 'GET /api/weekly-production': () => json(200, page([tables])) });
    renderApp(weekly, [Roles.Production]);

    const table = await screen.findByRole('table', { name: 'Weekly production' });
    expect(server.to('GET', '/api/weekly-production')[0]!.query.get('weekStart')).toBe(thisMonday());
    expect(screen.getByLabelText('Week')).toHaveValue(thisMonday());
    const row = within(table).getByText('TBL-OAK – Oak table').closest('tr')!;
    expect(within(row).getByText('10 pcs')).toBeInTheDocument();
    expect(within(row).getByText('7 pcs')).toBeInTheDocument();
    expect(within(row).getByText('−3 pcs')).toBeInTheDocument();
    expect(within(row).getByRole('link', { name: 'Receipts of TBL-OAK that week' })).toHaveAttribute(
      'href',
      expect.stringMatching(new RegExp(`^${receipts}\\?itemId=30&from=${thisMonday()}&to=\\d{4}-\\d{2}-\\d{2}$`)),
    );
  });

  it('opens the week of any day chosen, keeps its Monday in the address, and steps a week at a time', async () => {
    const user = userEvent.setup();
    const server = fakeApi({ 'GET /api/weekly-production': () => json(200, page([])) });
    const { router } = renderApp(`${weekly}?weekStart=2026-12-16`, [Roles.Production]); // a Wednesday

    expect(await screen.findByText('Nothing was planned to finish or received this week.')).toBeInTheDocument();
    expect(server.to('GET', '/api/weekly-production')[0]!.query.get('weekStart')).toBe('2026-12-14');
    expect(screen.getByRole('heading', { name: 'Dec 14, 2026 – Dec 20, 2026' })).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Previous week' }));
    await waitFor(() => expect(router.state.location.search).toBe('?weekStart=2026-12-07'));
    expect(server.to('GET', '/api/weekly-production').at(-1)!.query.get('weekStart')).toBe('2026-12-07');
  });

  it.each(['2026-02-31', '2026-13-01', '2027-02-29', 'soon'])(
    'opens this week, not some other one, for an address with %s',
    async (weekStart) => {
      const server = fakeApi({ 'GET /api/weekly-production': () => json(200, page([])) });
      renderApp(`${weekly}?weekStart=${weekStart}`, [Roles.Production]);
      await screen.findByText('Nothing was planned to finish or received this week.');
      expect(server.to('GET', '/api/weekly-production').map((call) => call.query.get('weekStart'))).toEqual([
        thisMonday(),
      ]);
    },
  );
});

describe('production receipts', () => {
  const receipt = {
    productionReceiptId: 12,
    receivedOn: '2026-12-15',
    productionOrderId: 5,
    orderNo: 'UE-2026-0005',
    orderStatus: 'IN_PROGRESS',
    orderStatusLabel: 'In progress',
    itemId: 30,
    itemCode: 'TBL-OAK',
    itemName: 'Oak table',
    unitCode: 'PIECE',
    unitLabel: 'pcs',
    locationId: 4,
    locationCode: 'FG-01',
    locationName: 'Finished goods',
    quantity: 3,
    plannedQuantity: 10,
    receivedSoFar: 7,
    remaining: 3,
    inspectedById: 2,
    inspectedByNo: 'E-0002',
    inspectedByName: 'Ayşe Yılmaz',
    notes: 'One scratched leg, sanded',
    movementId: 40,
  };

  it("shows each receipt with its ID, and from an order's page only that order's", async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'GET /api/production-receipts': () => json(200, page([receipt])),
      'GET /api/production-orders/{id}': () => json(200, { productionOrderId: 5, orderNo: 'UE-2026-0005' }),
      ...pickers,
    });
    const { router } = renderApp(`${receipts}?productionOrderId=5`, [Roles.Production]);

    const table = await screen.findByRole('table', { name: 'Production receipts' });
    expect(server.to('GET', '/api/production-receipts')[0]!.query.get('productionOrderId')).toBe('5');
    const row = within(table).getByRole('link', { name: 'UE-2026-0005' }).closest('tr')!;
    expect(within(row).getByText('12')).toBeInTheDocument();
    expect(within(row).getByText('3 pcs')).toBeInTheDocument();
    expect(within(row).getByText('7 of 10 pcs')).toBeInTheDocument();
    expect(within(row).getByText('Ayşe Yılmaz (E-0002)')).toBeInTheDocument();
    expect(await screen.findByText('Only order UE-2026-0005')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Show every order' }));
    await waitFor(() => expect(router.state.location.search).toBe(''));
    expect(server.to('GET', '/api/production-receipts').at(-1)!.query.get('productionOrderId')).toBeNull();
  });

  it('offers retired locations too, since goods were received into them', async () => {
    fakeApi({ 'GET /api/production-receipts': () => json(200, page([])), ...pickers });
    renderApp(receipts, [Roles.Production]);

    expect(await screen.findByText('Nothing has been received from production yet.')).toBeInTheDocument();
    expect(await screen.findByRole('option', { name: 'FG-01 – Finished goods' })).toBeInTheDocument();
  });

  it('offers every location and item, however many there are, and leaves out a day that does not exist', async () => {
    const user = userEvent.setup();
    const many = <T,>(row: (id: number) => T) => Array.from({ length: 201 }, (_, index) => row(index + 1));
    const server = fakeApi({
      'GET /api/production-receipts': () => json(200, page([])),
      'GET /api/items': (call) =>
        json(
          200,
          pageOf(
            many((itemId) => ({ itemId, itemCode: `T-${itemId}`, itemName: 'Table' })),
            call,
          ),
        ),
      'GET /api/stock-locations': (call) =>
        json(
          200,
          pageOf(
            many((id) => ({ locationId: id, locationCode: `L-${id}`, locationName: 'Hall' })),
            call,
          ),
        ),
    });
    renderApp(`${receipts}?from=2026-02-31&to=2026-12-31`, [Roles.Production]);

    const last = await screen.findByRole('option', { name: 'L-201 – Hall' });
    expect(await screen.findByRole('option', { name: 'T-201 – Table' })).toBeInTheDocument();
    const [first] = server.to('GET', '/api/production-receipts');
    expect([first!.query.get('from'), first!.query.get('to')]).toEqual([null, '2026-12-31']);
    await user.selectOptions(screen.getByLabelText('Location'), last);
    await waitFor(() =>
      expect(server.to('GET', '/api/production-receipts').at(-1)!.query.get('locationId')).toBe('201'),
    );
  });
});
