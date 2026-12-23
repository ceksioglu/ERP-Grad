import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { pendingSaves } from '@/shared/api/pending';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page, problem } from '@/test/fake-api';
import { reconnect } from '@/test/reconnect';
import { renderApp } from '@/test/render';

// The production order screens, with the API's answers faked. The API's rules (MFG-9 to MFG-21) have their own tests
// in tests/Erp.IntegrationTests/Manufacturing.

const cutting = {
  orderOperationId: 81,
  operationNo: 10,
  operationName: 'Cutting',
  workCenterCode: 'WC-KESIM',
  plannedSetupMinutes: 15,
  plannedRunMinutes: 90,
  status: 'WAITING',
  statusLabel: 'Waiting',
  operatorId: null,
};
const assembly = {
  ...cutting,
  orderOperationId: 82,
  operationNo: 20,
  operationName: 'Assembly',
  workCenterCode: 'WC-MONTAJ',
  plannedSetupMinutes: 10,
  plannedRunMinutes: 60,
};
const board = {
  componentItemId: 50,
  itemCode: 'OAK-BOARD',
  itemName: 'Oak board',
  unitCode: 'M2',
  unitLabel: 'm²',
  requiredQuantity: 7.5,
  issuedQuantity: 0,
  splitExtraQuantity: 0,
};
const top = {
  ...board,
  componentItemId: 60,
  itemCode: 'TOP-OAK',
  itemName: 'Oak top',
  unitCode: 'PIECE',
  unitLabel: 'pcs',
  requiredQuantity: 3,
};
const planned = {
  productionOrderId: 5,
  orderNo: 'UE-2027-0005',
  planId: 4,
  planNo: 'PP-2027-0004',
  planStatus: 'APPROVED',
  planStatusLabel: 'Approved',
  planLineId: 11,
  itemId: 30,
  itemCode: 'TBL-OAK',
  itemName: 'Oak table',
  unitCode: 'PIECE',
  unitLabel: 'pcs',
  bomId: 3,
  bomRevision: 'B',
  routingId: 2,
  routingRevision: 'A',
  plannedQuantity: 3,
  receivedQuantity: 0,
  status: 'PLANNED',
  statusLabel: 'Planned',
  plannedStartDate: '2027-01-11',
  plannedFinishDate: '2027-01-15',
  actualStartDate: null,
  actualFinishDate: null,
  responsibleEmployeeId: 2,
  components: [board, top],
  operations: [cutting, assembly],
};
const released = { ...planned, status: 'RELEASED', statusLabel: 'Released' };
const inProgress = {
  ...planned,
  status: 'IN_PROGRESS',
  statusLabel: 'In progress',
  actualStartDate: '2026-12-19',
  components: [
    { ...board, issuedQuantity: 7.5 },
    { ...top, issuedQuantity: 3 },
  ],
  operations: [
    { ...cutting, status: 'COMPLETED', statusLabel: 'Completed', operatorId: 3 },
    { ...assembly, status: 'IN_PROGRESS', statusLabel: 'In progress', operatorId: 3 },
  ],
};
const summary = {
  productionOrderId: 5,
  orderNo: 'UE-2027-0005',
  itemId: 30,
  itemCode: 'TBL-OAK',
  itemName: 'Oak table',
  plannedQuantity: 3,
  receivedQuantity: 0,
  status: 'PLANNED',
  statusLabel: 'Planned',
  plannedStartDate: '2027-01-11',
  plannedFinishDate: '2027-01-15',
  responsibleEmployeeId: 2,
};
const ayse = {
  employeeId: 2,
  employeeNo: 'E-0002',
  firstName: 'Ayşe',
  lastName: 'Yılmaz',
  email: null,
  phone: null,
  isActive: true,
};
const mehmet = { ...ayse, employeeId: 3, employeeNo: 'E-0003', firstName: 'Mehmet', lastName: 'Kaya' };
const locations = [
  {
    locationId: 1,
    locationCode: 'WH-01',
    locationName: 'Main warehouse',
    locationType: 'WAREHOUSE',
    locationTypeLabel: 'Warehouse',
    isActive: true,
  },
  {
    locationId: 2,
    locationCode: 'FG-01',
    locationName: 'Finished goods',
    locationType: 'WAREHOUSE',
    locationTypeLabel: 'Warehouse',
    isActive: true,
  },
];
const boardStock = [
  {
    locationId: 1,
    locationCode: 'WH-01',
    itemId: 50,
    itemCode: 'OAK-BOARD',
    itemName: 'Oak board',
    unitCode: 'M2',
    unitLabel: 'm²',
    quantity: 12,
  },
];
const table = {
  itemId: 30,
  itemCode: 'TBL-OAK',
  itemName: 'Oak table',
  description: null,
  categoryCode: 'FINISHED',
  categoryLabel: 'Finished goods',
  unitCode: 'PIECE',
  unitLabel: 'pcs',
  isPurchasable: false,
  isManufacturable: true,
  isConsumable: false,
  isSellable: true,
  isSerialized: false,
  standardCost: null,
  listPrice: null,
  reorderLevel: null,
  leadTimeDays: null,
  isActive: true,
};
const receipt = {
  productionReceiptId: 12,
  receivedOn: '2026-12-19',
  productionOrderId: 5,
  orderNo: 'UE-2027-0005',
  orderStatus: 'IN_PROGRESS',
  orderStatusLabel: 'In progress',
  itemId: 30,
  itemCode: 'TBL-OAK',
  itemName: 'Oak table',
  unitCode: 'PIECE',
  unitLabel: 'pcs',
  locationId: 2,
  locationCode: 'FG-01',
  locationName: 'Finished goods',
  quantity: 3,
  plannedQuantity: 3,
  receivedSoFar: 3,
  remaining: 0,
  inspectedById: 2,
  inspectedByNo: 'E-0002',
  inspectedByName: 'Ayşe Yılmaz',
  notes: 'All fine',
  movementId: 300,
};
const planLine = {
  planLineId: 11,
  lineNo: 1,
  itemId: 30,
  itemCode: 'TBL-OAK',
  itemName: 'Oak table',
  unitCode: 'PIECE',
  unitLabel: 'pcs',
  salesOrderLineId: 70,
  salesOrderNo: 'SO-2027-0012',
  plannedQuantity: 5,
  assignedQuantity: 2,
  plannedStartDate: '2027-01-11',
  plannedFinishDate: '2027-01-15',
};
const plan = {
  planId: 4,
  planNo: 'PP-2027-0004',
  planName: 'January tables',
  periodStart: '2027-01-04',
  periodEnd: '2027-01-29',
  status: 'APPROVED',
  statusLabel: 'Approved',
  createdBy: 2,
  approvedBy: 2,
  lines: [planLine],
};
const list = '/manufacturing/orders';

/** The routes an order's page reads. */
function orderRoutes(order: object | object[] = planned, item: object = table) {
  return {
    'GET /api/production-orders/{id}': Array.isArray(order)
      ? order.map((one) => json(200, one))
      : () => json(200, order),
    'GET /api/production-receipts': () => json(200, page([])),
    'GET /api/item-units': () => json(200, page([])),
    'GET /api/items/{id}': () => json(200, item),
    'GET /api/employees/{id}': (call: { path: string }) => json(200, call.path.endsWith('/3') ? mehmet : ayse),
    'GET /api/employees': () => json(200, page([ayse, mehmet])),
    'GET /api/stock-locations': () => json(200, page(locations)),
    'GET /api/stock/balances': () => json(200, page(boardStock)),
  };
}

describe('the order list', () => {
  it('shows each order with what was received of it, and keeps the status filter in the address', async () => {
    const user = userEvent.setup();
    const server = fakeApi({ 'GET /api/production-orders': () => json(200, page([summary])) });
    const { router } = renderApp(list, [Roles.Production]);

    const row = (await screen.findByRole('link', { name: 'UE-2027-0005' })).closest('tr')!;
    expect(within(row).getByText('TBL-OAK – Oak table')).toBeInTheDocument();
    expect(within(row).getByText('0 of 3')).toBeInTheDocument();
    expect(within(row).getByText('Planned')).toBeInTheDocument();
    expect(within(row).getByText('Jan 11, 2027 – Jan 15, 2027')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'New order' })).toBeInTheDocument();

    await user.selectOptions(screen.getByLabelText('Status'), 'In progress');

    await waitFor(() => expect(server.to('GET', '/api/production-orders')).toHaveLength(2));
    expect(server.to('GET', '/api/production-orders')[1]!.query.get('status')).toBe('IN_PROGRESS');
    expect(router.state.location.search).toBe('?status=IN_PROGRESS');
  });

  it("shows only a plan's orders when the address names the plan", async () => {
    const server = fakeApi({
      'GET /api/production-orders': () => json(200, page([summary])),
      'GET /api/production-plans/{id}': () => json(200, plan),
    });
    renderApp(`${list}?planId=4`, [Roles.Production]);

    expect(await screen.findByText('Only plan PP-2027-0004')).toBeInTheDocument();
    expect(server.to('GET', '/api/production-orders')[0]!.query.get('planId')).toBe('4');
    expect(screen.getByRole('link', { name: 'New order' })).toHaveAttribute('href', `${list}/new?planId=4`);
  });

  it('shows the empty state', async () => {
    fakeApi({ 'GET /api/production-orders': () => json(200, page([])) });
    renderApp(list, [Roles.Production]);

    expect(await screen.findByText('No production orders yet.')).toBeInTheDocument();
  });
});

describe('a new order', () => {
  it('keeps what was typed when it is refused, opened from a plan line', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'POST /api/production-orders': () => problem(409, 'order_outside_plan_period', 'Outside the plan period.'),
      'GET /api/production-plans': () => json(200, page([{ ...plan, lineCount: 1 }])),
      'GET /api/production-plans/{id}': () => json(200, plan),
      ...orderRoutes(),
    });
    renderApp(`${list}/new?planId=4&lineId=11`, [Roles.Production]);
    const quantity = await screen.findByLabelText('Quantity');
    await user.clear(quantity);
    await user.type(quantity, '1');
    await user.click(screen.getByRole('button', { name: 'Create order' }));

    expect(await screen.findByText('Outside the plan period.')).toBeInTheDocument();
    expect(screen.getByLabelText('Quantity')).toHaveValue('1');
    await user.click(screen.getByRole('button', { name: 'Create order' }));
    await waitFor(() => expect(server.writes()).toHaveLength(2));
    expect(server.writes()[1]!.body).toMatchObject({ productionPlanLineId: 11, plannedQuantity: 1 });
  });

  it('keeps the plan and line chosen in the empty form when it is refused', async () => {
    const user = userEvent.setup();
    fakeApi({
      'POST /api/production-orders': () => problem(409, 'order_outside_plan_period', 'Outside the plan period.'),
      'GET /api/production-plans': () => json(200, page([{ ...plan, lineCount: 1 }])),
      'GET /api/production-plans/{id}': () => json(200, plan),
      ...orderRoutes(),
    });
    renderApp(`${list}/new`, [Roles.Production]);
    await screen.findByRole('option', { name: /PP-2027-0004/ });
    await user.selectOptions(screen.getByLabelText('Plan'), '4');
    await screen.findByRole('option', { name: /TBL-OAK/ });
    await user.selectOptions(screen.getByLabelText('Plan line'), '11');
    await user.click(screen.getByRole('button', { name: 'Create order' }));

    expect(await screen.findByText('Outside the plan period.')).toBeInTheDocument();
    expect(screen.getByLabelText('Plan')).toHaveValue('4');
    expect(screen.getByLabelText('Plan line')).toHaveValue('11');
    expect(screen.getByLabelText('Quantity')).toHaveValue('3');
  });

  it("opens from a plan line with what's left of it, and sends the line, quantity and dates", async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'POST /api/production-orders': () => json(201, planned),
      'GET /api/production-plans': () => json(200, page([{ ...plan, lineCount: 1 }])),
      'GET /api/production-plans/{id}': () => json(200, plan),
      ...orderRoutes(),
    });
    const { router } = renderApp(`${list}/new?planId=4&lineId=11`, [Roles.Production]);

    expect(await screen.findByLabelText('Quantity')).toHaveValue('3');
    expect(screen.getByLabelText('Plan line')).toHaveAccessibleDescription(
      'Planned 5 pcs for SO-2027-0012; 3 pcs not in an order yet.',
    );
    expect(screen.getByLabelText('Planned start')).toHaveValue('2027-01-11');
    await user.click(screen.getByRole('button', { name: 'Create order' }));

    await waitFor(() => expect(router.state.location.pathname).toBe(`${list}/5`));
    const [post] = server.writes();
    expect(post!.body).toEqual({
      productionPlanLineId: 11,
      plannedQuantity: 3,
      plannedStartDate: '2027-01-11',
      plannedFinishDate: '2027-01-15',
      responsibleEmployeeId: null,
    });
    expect(post!.headers.get('Idempotency-Key')).toBeTruthy();
  });

  it('needs a plan line, and sends nothing without one', async () => {
    const user = userEvent.setup();
    const server = fakeApi({ 'GET /api/production-plans': () => json(200, page([])), ...orderRoutes() });
    renderApp(`${list}/new`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Create order' }));

    expect(screen.getByLabelText('Plan line')).toHaveAccessibleDescription('Fill this in.');
    expect(server.writes()).toEqual([]);
  });
});

describe("an order's page", () => {
  it('shows its plan, who is responsible, its materials and its operations', async () => {
    fakeApi(orderRoutes());
    renderApp(`${list}/5`, [Roles.Production]);

    expect(await screen.findByText('Ayşe Yılmaz (E-0002)')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'PP-2027-0004' })).toHaveAttribute('href', '/manufacturing/plans/4');
    expect(screen.getByRole('link', { name: 'BOM B' })).toHaveAttribute('href', '/manufacturing/boms/3');
    expect(screen.getByRole('link', { name: 'routing A' })).toHaveAttribute('href', '/manufacturing/routings/2');
    const materials = screen.getByRole('region', { name: 'Materials' });
    const boardRow = within(materials).getByText('OAK-BOARD – Oak board').closest('tr')!;
    expect(within(boardRow).getAllByText('7.5 m²')).toHaveLength(2); // required, and still to issue
    const operations = screen.getByRole('region', { name: 'Operations' });
    expect(within(operations).getByText('15 setup, 90 run')).toBeInTheDocument();
    expect(await screen.findByText('Nothing received yet.')).toBeInTheDocument();
    // Planned: material and operations wait for release and start.
    expect(within(materials).queryByRole('button', { name: 'Issue' })).not.toBeInTheDocument();
    expect(within(operations).queryByRole('button', { name: 'Start' })).not.toBeInTheDocument();
  });

  it('warns when splitting the plan line takes more material than one order would, until the order is done', async () => {
    const components = [board, { ...top, splitExtraQuantity: 14 }];
    const routes = (order: object) => ({ ...orderRoutes(), 'GET /api/production-orders/{id}': () => json(200, order) });
    fakeApi(routes({ ...planned, components }));
    const open = renderApp(`${list}/5`, [Roles.Production]);
    const warning = await screen.findByText(/require more material than one order/);
    expect(warning).toHaveTextContent('Extra so far: 14 pcs of TOP-OAK – Oak top.');
    expect(warning).toHaveTextContent('nothing received yet can be cancelled');
    expect(warning).not.toHaveTextContent('OAK-BOARD');
    open.unmount();

    fakeApi(routes({ ...inProgress, status: 'COMPLETED', statusLabel: 'Completed', receivedQuantity: 3, components }));
    renderApp(`${list}/5`, [Roles.Production]);
    expect(await screen.findByRole('region', { name: 'Materials' })).toBeInTheDocument();
    expect(screen.queryByText(/require more material than one order/)).not.toBeInTheDocument();
  });

  it('asks before releasing, releases with a key, and then offers Start and material issues', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'POST /api/production-orders/{id}/release': () => json(200, released),
      ...orderRoutes([planned, released]),
    });
    renderApp(`${list}/5`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Release' }));
    await user.click(
      within(screen.getByRole('dialog', { name: 'Release UE-2027-0005?' })).getByRole('button', { name: 'Release' }),
    );

    expect(await screen.findByRole('button', { name: 'Start' })).toBeInTheDocument();
    expect(screen.getAllByRole('button', { name: 'Issue' })).toHaveLength(2);
    const [post] = server.writes();
    expect(post!.path).toBe('/api/production-orders/5/release');
    expect(post!.headers.get('Idempotency-Key')).toBeTruthy();
  });

  it("issues material from a location, showing each location's stock, and fills in what's still to issue", async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'POST /api/production-orders/{id}/material-issues': () =>
        json(201, {
          materialMovementId: 1,
          movementId: 200,
          componentItemId: 50,
          issuedQuantity: 7.5,
          requiredQuantity: 7.5,
        }),
      ...orderRoutes(released),
    });
    renderApp(`${list}/5`, [Roles.Production]);

    const materials = await screen.findByRole('region', { name: 'Materials' });
    const boardRow = within(materials).getByText('OAK-BOARD – Oak board').closest('tr')!;
    await user.click(within(boardRow).getByRole('button', { name: 'Issue' }));
    const dialog = screen.getByRole('dialog', { name: 'Issue OAK-BOARD – Oak board' });
    expect(within(dialog).getByLabelText('Quantity')).toHaveValue('7.5');
    await user.selectOptions(
      within(dialog).getByLabelText('From'),
      await within(dialog).findByRole('option', { name: 'WH-01 – Main warehouse · 12 m² on hand' }),
    );
    await user.click(within(dialog).getByRole('button', { name: 'Issue' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    const [post] = server.writes();
    expect(post!.path).toBe('/api/production-orders/5/material-issues');
    expect(post!.body).toEqual({ componentItemId: 50, locationId: 1, quantity: 7.5, date: null });
    expect(post!.headers.get('Idempotency-Key')).toBeTruthy();
    expect(await within(materials).findByText('Saved.')).toBeInTheDocument();
    expect(server.to('GET', '/api/stock/balances')[0]!.query.get('itemId')).toBe('50');
  });

  it("keeps only the latest action's message: starting the order drops the material issue's", async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'POST /api/production-orders/{id}/material-issues': () =>
        json(201, {
          materialMovementId: 1,
          movementId: 200,
          componentItemId: 50,
          issuedQuantity: 7.5,
          requiredQuantity: 7.5,
        }),
      'POST /api/production-orders/{id}/start': () => json(200, inProgress),
      ...orderRoutes([released, released, inProgress]),
    });
    renderApp(`${list}/5`, [Roles.Production]);

    const materials = await screen.findByRole('region', { name: 'Materials' });
    await user.click(within(materials).getAllByRole('button', { name: 'Issue' })[0]!);
    const dialog = screen.getByRole('dialog');
    await user.selectOptions(
      within(dialog).getByLabelText('From'),
      await within(dialog).findByRole('option', { name: /WH-01/ }),
    );
    await user.click(within(dialog).getByRole('button', { name: 'Issue' }));
    await within(materials).findByText('Saved.');
    await user.click(screen.getByRole('button', { name: 'Start' }));
    await user.click(
      within(screen.getByRole('dialog', { name: 'Start UE-2027-0005?' })).getByRole('button', { name: 'Start' }),
    );

    await screen.findByRole('button', { name: 'Receive goods' });
    expect(server.to('POST', '/api/production-orders/5/start')[0]!.body).toEqual({ date: null });
    expect(screen.getAllByText('Saved.')).toHaveLength(1);
    expect(within(materials).queryByText('Saved.')).not.toBeInTheDocument();
  });

  it('starts on an earlier day when material was issued before: a start after the first issue is refused', async () => {
    const user = userEvent.setup();
    const issued = { ...released, components: [{ ...board, issuedQuantity: 7.5 }, top] };
    const server = fakeApi({
      'POST /api/production-orders/{id}/start': () => json(200, { ...inProgress, actualStartDate: '2026-12-14' }),
      ...orderRoutes([issued, inProgress]),
    });
    renderApp(`${list}/5`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Start' }));
    const dialog = screen.getByRole('dialog', { name: 'Start UE-2027-0005?' });
    const date = within(dialog).getByLabelText(/Date/);
    expect(date).toHaveAccessibleDescription(/can't start later than the first issue/);
    await user.type(date, '2026-12-14');
    await user.click(within(dialog).getByRole('button', { name: 'Start' }));

    await waitFor(() => expect(server.writes()).toHaveLength(1));
    expect(server.writes()[0]!.path).toBe('/api/production-orders/5/start');
    expect(server.writes()[0]!.body).toEqual({ date: '2026-12-14' });
    expect(server.writes()[0]!.headers.get('Idempotency-Key')).toBeTruthy();
  });

  it.each([
    { name: 'Release', now: planned, then: released },
    { name: 'Start', now: released, then: inProgress },
    { name: 'Hand over', now: planned, then: released },
    { name: 'Issue', now: released, then: released },
    { name: 'Receive goods', now: inProgress, then: inProgress },
  ])('an open "$name" dialog sends nothing while the order is being read again', async ({ name, now, then }) => {
    const user = userEvent.setup();
    let reload = (_: Response) => {};
    let reads = 0;
    const server = fakeApi({
      ...orderRoutes(now),
      'GET /api/production-orders/{id}': () =>
        reads++ === 0 ? json(200, now) : new Promise<Response>((resolve) => (reload = resolve)),
    });
    renderApp(`${list}/5`, [Roles.Production]);
    await user.click((await screen.findAllByRole('button', { name }))[0]!);
    const yes = within(screen.getByRole('dialog')).getByRole('button', { name });

    reconnect();
    await waitFor(() => expect(yes).toBeDisabled());
    reload(json(200, then));
    // The dialog goes with its action; one that is still possible can be sent again.
    await waitFor(() => expect(yes.isConnected && (yes as HTMLButtonElement).disabled).toBe(false));
    expect(server.writes()).toEqual([]);
  });

  it('takes a late receipt on a completed order that made fewer than planned, dated the day it completed', async () => {
    const user = userEvent.setup();
    const short = {
      ...inProgress,
      status: 'COMPLETED',
      statusLabel: 'Completed',
      receivedQuantity: 2,
      actualFinishDate: '2026-12-18',
    };
    fakeApi(orderRoutes(short));
    renderApp(`${list}/5`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Receive goods' }));
    const dialog = screen.getByRole('dialog', { name: 'Receive goods from UE-2027-0005' });
    expect(within(dialog).getByLabelText('Quantity')).toHaveValue('1');
    const date = within(dialog).getByLabelText(/Date/);
    expect(date).toHaveValue('2026-12-18');
    expect(date).toHaveAccessibleDescription('It completed on Dec 18, 2026: date the receipt that day or earlier.');
  });

  it('offers no late receipt once the plan is closed, and still does on an open plan', async () => {
    const short = {
      ...inProgress,
      status: 'COMPLETED',
      statusLabel: 'Completed',
      receivedQuantity: 2,
      actualFinishDate: '2026-12-18',
    };
    fakeApi(orderRoutes({ ...short, planStatus: 'CLOSED', planStatusLabel: 'Closed' }));
    const closed = renderApp(`${list}/5`, [Roles.Production]);

    expect(await screen.findByRole('heading', { name: /UE-2027-0005/ })).toBeInTheDocument();
    expect(await screen.findByText('Nothing received yet.')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Receive goods' })).not.toBeInTheDocument();
    closed.unmount();

    fakeApi(orderRoutes(short));
    renderApp(`${list}/5`, [Roles.Production]);
    expect(await screen.findByRole('button', { name: 'Receive goods' })).toBeInTheDocument();
  });

  it("keeps the material dialog open with the API's refusal", async () => {
    const user = userEvent.setup();
    fakeApi({
      'POST /api/production-orders/{id}/material-issues': () =>
        problem(409, 'insufficient_stock', 'WH-01 has only 2 m² of OAK-BOARD.'),
      ...orderRoutes(released),
    });
    renderApp(`${list}/5`, [Roles.Production]);

    const materials = await screen.findByRole('region', { name: 'Materials' });
    await user.click(within(materials).getAllByRole('button', { name: 'Issue' })[0]!);
    const dialog = screen.getByRole('dialog');
    await user.selectOptions(
      within(dialog).getByLabelText('From'),
      await within(dialog).findByRole('option', { name: /WH-01/ }),
    );
    await user.click(within(dialog).getByRole('button', { name: 'Issue' }));

    expect(await within(dialog).findByText('WH-01 has only 2 m² of OAK-BOARD.')).toBeInTheDocument();
    expect(within(dialog).getByLabelText('Quantity')).toBeEnabled();
  });

  it('offers each operation in turn: the next one to start, or the started one to complete', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'POST /api/production-orders/{id}/operations/{operationId}/complete': () => json(200, inProgress),
      ...orderRoutes(inProgress),
    });
    renderApp(`${list}/5`, [Roles.Production]);

    const operations = await screen.findByRole('region', { name: 'Operations' });
    expect(await within(operations).findAllByText('Mehmet Kaya (E-0003)')).toHaveLength(2);
    const cuttingRow = within(operations).getByText('Cutting').closest('tr')!;
    expect(within(cuttingRow).queryByRole('button')).not.toBeInTheDocument();
    const assemblyRow = within(operations).getByText('Assembly').closest('tr')!;
    await user.click(within(assemblyRow).getByRole('button', { name: 'Complete' }));
    await user.click(
      within(screen.getByRole('dialog', { name: 'Complete step 20, Assembly?' })).getByRole('button', {
        name: 'Complete',
      }),
    );

    await waitFor(() => expect(server.writes()).toHaveLength(1));
    expect(server.writes()[0]!.path).toBe('/api/production-orders/5/operations/82/complete');
  });

  it('receives goods with a serial number for each unit, and shows the receipt for the report', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'POST /api/production-orders/{id}/receipts': () =>
        json(201, {
          productionReceiptId: 12,
          movementId: 300,
          receivedQuantity: 3,
          plannedQuantity: 3,
          serialNumbers: ['T-1', 'T-2', 'T-3'],
        }),
      ...orderRoutes(inProgress, { ...table, isSerialized: true }),
      'GET /api/production-receipts': [json(200, page([])), json(200, page([receipt]))],
    });
    renderApp(`${list}/5`, [Roles.Production]);

    const receipts = await screen.findByRole('region', { name: 'Goods received' });
    expect(within(receipts).getByText(/order_id=5 /)).toBeInTheDocument();
    await user.click(await within(receipts).findByRole('button', { name: 'Receive goods' }));
    const dialog = screen.getByRole('dialog', { name: 'Receive goods from UE-2027-0005' });
    expect(within(dialog).getByLabelText('Quantity')).toHaveValue('3');
    await user.selectOptions(
      within(dialog).getByLabelText('Into'),
      await within(dialog).findByRole('option', { name: 'FG-01 – Finished goods' }),
    );
    await user.type(within(dialog).getByLabelText('Serial numbers'), 'T-1, T-2');
    await user.click(within(dialog).getByRole('button', { name: 'Receive goods' }));

    expect(within(dialog).getByLabelText('Serial numbers')).toHaveAccessibleDescription(
      /2 serial numbers for 3 units: type one for each unit\./,
    );
    expect(server.writes()).toEqual([]);

    await user.type(within(dialog).getByLabelText('Serial numbers'), ' T-3');
    await user.click(within(dialog).getByRole('button', { name: 'Receive goods' }));

    expect(await within(receipts).findByText('Saved as receipt #12.')).toBeInTheDocument();
    const [post] = server.writes();
    expect(post!.path).toBe('/api/production-orders/5/receipts');
    expect(post!.body).toEqual({
      locationId: 2,
      quantity: 3,
      date: null,
      serialNumbers: ['T-1', 'T-2', 'T-3'],
      notes: null,
    });
    expect(post!.headers.get('Idempotency-Key')).toBeTruthy();
    const row = (await within(receipts).findByText('#12')).closest('tr')!;
    expect(within(row).getByText('FG-01')).toBeInTheDocument();
    expect(within(row).getByText('Ayşe Yılmaz')).toBeInTheDocument();
    expect(within(receipts).getByRole('link', { name: 'Open the report' })).toHaveAttribute(
      'href',
      '/manufacturing/reports/production-receipts?productionOrderId=5',
    );
  });

  it('offers Complete once something is received, and no Cancel', async () => {
    fakeApi(
      orderRoutes({
        ...inProgress,
        receivedQuantity: 3,
        operations: inProgress.operations.map((one) => ({ ...one, status: 'COMPLETED', statusLabel: 'Completed' })),
      }),
    );
    renderApp(`${list}/5`, [Roles.Production]);

    expect(await screen.findByRole('button', { name: 'Complete' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Cancel order' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Receive goods' })).not.toBeInTheDocument();
  });

  it('offers Return on a completed order only when it made fewer than planned', async () => {
    const completed = { ...inProgress, status: 'COMPLETED', statusLabel: 'Completed', receivedQuantity: 3 };
    fakeApi(orderRoutes([completed]));
    const first = renderApp(`${list}/5`, [Roles.Production]);
    await screen.findByRole('region', { name: 'Materials' });
    expect(screen.queryByRole('button', { name: 'Return' })).not.toBeInTheDocument();
    first.unmount();

    fakeApi(orderRoutes({ ...completed, receivedQuantity: 2 }));
    renderApp(`${list}/5`, [Roles.Production]);
    expect(await screen.findAllByRole('button', { name: 'Return' })).toHaveLength(2);
  });

  it('hands the order over to another employee', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'PUT /api/production-orders/{id}/responsible': () => json(200, { ...planned, responsibleEmployeeId: 3 }),
      ...orderRoutes(),
    });
    renderApp(`${list}/5`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Hand over' }));
    const dialog = screen.getByRole('dialog', { name: 'Hand UE-2027-0005 over' });
    expect(within(dialog).queryByRole('option', { name: 'Ayşe Yılmaz (E-0002)' })).not.toBeInTheDocument();
    await user.selectOptions(
      within(dialog).getByLabelText('To'),
      await within(dialog).findByRole('option', { name: 'Mehmet Kaya (E-0003)' }),
    );
    await user.click(within(dialog).getByRole('button', { name: 'Hand over' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(server.writes()[0]!.body).toEqual({ employeeId: 3 });
  });

  it('reopens a receipt that had no clear answer, locked, and Retry sends it with the same key', async () => {
    pendingSaves.write(7, 'manufacturing.order.5.receipt', {
      key: '5d2c8a44-7f1e-4b3a-9c6d-1e2f3a4b5c6d',
      startedAt: '2026-12-19T10:00:00Z',
      request: {
        method: 'post',
        path: '/api/production-orders/{id}/receipts',
        params: { path: { id: 5 } },
        body: { locationId: 2, quantity: 2, date: null, serialNumbers: null, notes: 'Second batch' },
      },
    });
    const user = userEvent.setup();
    const server = fakeApi({
      'POST /api/production-orders/{id}/receipts': () =>
        json(201, {
          productionReceiptId: 13,
          movementId: 301,
          receivedQuantity: 2,
          plannedQuantity: 3,
          serialNumbers: [],
        }),
      ...orderRoutes(inProgress),
    });
    renderApp(`${list}/5`, [Roles.Production]);

    const dialog = await screen.findByRole('dialog', { name: 'Receive goods from UE-2027-0005' });
    expect(within(dialog).getByLabelText('Quantity')).toHaveValue('2');
    expect(within(dialog).getByLabelText('Quantity')).toBeDisabled();
    await user.click(within(dialog).getByRole('button', { name: 'Retry' }));

    await waitFor(() => expect(server.writes()).toHaveLength(1));
    expect(server.writes()[0]!.headers.get('Idempotency-Key')).toBe('5d2c8a44-7f1e-4b3a-9c6d-1e2f3a4b5c6d');
    expect(await screen.findByText('Saved as receipt #13.')).toBeInTheDocument();
  });
});

describe('from an approved plan', () => {
  it("offers a new order on each line with quantity left, and the plan's orders", async () => {
    fakeApi({
      'GET /api/production-plans/{id}': () => json(200, plan),
      'GET /api/production-plans/{id}/requirements': () =>
        json(200, {
          planId: 4,
          planNo: 'PP-2027-0004',
          status: 'APPROVED',
          statusLabel: 'Approved',
          isPreview: false,
          components: [],
          linesToAdd: [],
        }),
      'GET /api/employees/{id}': () => json(200, ayse),
    });
    renderApp('/manufacturing/plans/4', [Roles.Production]);

    const lines = await screen.findByRole('region', { name: 'Lines' });
    expect(await within(lines).findByRole('link', { name: 'New order' })).toHaveAttribute(
      'href',
      `${list}/new?planId=4&lineId=11`,
    );
    const links = screen.getAllByRole('link', { name: 'Production orders' }).map((link) => link.getAttribute('href'));
    expect(links).toContain(`${list}?planId=4`);
  });
});

describe('for Sales, who can read but not write', () => {
  it('shows the list without "New order"', async () => {
    fakeApi({ 'GET /api/production-orders': () => json(200, page([summary])) });
    renderApp(list, [Roles.Sales]);

    expect(await screen.findByRole('link', { name: 'UE-2027-0005' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'New order' })).not.toBeInTheDocument();
  });

  it('shows an order in progress with no actions', async () => {
    fakeApi(orderRoutes(inProgress));
    renderApp(`${list}/5`, [Roles.Sales]);

    expect(await screen.findByText('Ayşe Yılmaz (E-0002)')).toBeInTheDocument();
    for (const name of ['Complete', 'Cancel order', 'Hand over', 'Receive goods', 'Return', 'Start']) {
      expect(screen.queryByRole('button', { name })).not.toBeInTheDocument();
    }
  });
});
