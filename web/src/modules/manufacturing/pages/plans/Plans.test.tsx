import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { pendingSaves } from '@/shared/api/pending';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page, problem, type Reply } from '@/test/fake-api';
import { reconnect } from '@/test/reconnect';
import { renderApp } from '@/test/render';

// The production plan screens, with the API's answers faked. The API's rules (MFG-5 to MFG-8, MFG-23) have their
// own tests in tests/Erp.IntegrationTests/Manufacturing.

const line = {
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
  assignedQuantity: 0,
  plannedStartDate: '2027-01-11',
  plannedFinishDate: '2027-01-15',
};
const draft = {
  planId: 4,
  planNo: 'PP-2027-0004',
  planName: 'January tables',
  periodStart: '2027-01-04',
  periodEnd: '2027-01-29',
  status: 'DRAFT',
  statusLabel: 'Draft',
  createdBy: 2,
  approvedBy: null,
  lines: [line],
};
const approved = { ...draft, status: 'APPROVED', statusLabel: 'Approved', approvedBy: 2 };
const summary = {
  planId: 4,
  planNo: 'PP-2027-0004',
  planName: 'January tables',
  periodStart: '2027-01-04',
  periodEnd: '2027-01-29',
  status: 'DRAFT',
  statusLabel: 'Draft',
  lineCount: 1,
};
const employee = {
  employeeId: 2,
  employeeNo: 'E-0002',
  firstName: 'Ayşe',
  lastName: 'Yılmaz',
  email: null,
  phone: null,
  isActive: true,
};
const preview = {
  planId: 4,
  planNo: 'PP-2027-0004',
  status: 'DRAFT',
  statusLabel: 'Draft',
  isPreview: true,
  components: [
    {
      itemId: 50,
      itemCode: 'OAK-BOARD',
      itemName: 'Oak board',
      unitCode: 'M2',
      unitLabel: 'm²',
      grossRequirement: 12.5,
      onHand: 6,
      claimedByOtherPlans: 2,
      plannedProduction: 0,
      toBuy: 8.5,
      neededBy: '2027-01-11',
    },
    {
      itemId: 60,
      itemCode: 'TOP-OAK',
      itemName: 'Oak top',
      unitCode: 'PIECE',
      unitLabel: 'pcs',
      grossRequirement: 5,
      onHand: 0,
      claimedByOtherPlans: 0,
      plannedProduction: 5,
      toBuy: 0,
      neededBy: '2027-01-11',
    },
  ],
  linesToAdd: [
    {
      itemId: 60,
      itemCode: 'TOP-OAK',
      itemName: 'Oak top',
      plannedQuantity: 5,
      plannedStartDate: '2027-01-06',
      plannedFinishDate: '2027-01-10',
    },
  ],
};
const items = page([
  { itemId: 30, itemCode: 'TBL-OAK', itemName: 'Oak table', unitCode: 'PIECE', unitLabel: 'pcs' },
  { itemId: 31, itemCode: 'CHR-OAK', itemName: 'Oak chair', unitCode: 'PIECE', unitLabel: 'pcs' },
]);
const orderLine = {
  salesOrderLineId: 71,
  salesOrderId: 13,
  salesOrderNo: 'SO-2027-0013',
  orderedOn: '2027-01-05',
  lineNo: 2,
  itemId: 31,
  itemCode: 'CHR-OAK',
  itemName: 'Oak chair',
  unitCode: 'PIECE',
  unitLabel: 'pcs',
  quantity: 8,
  plannedQuantity: 3,
  leftToPlan: 5,
};
const list = '/manufacturing/plans';

/** The routes a plan's page reads. Order lines come before {id}: the first route that matches answers. */
function planRoutes(plan: object | object[] = draft) {
  return {
    'GET /api/production-plans/order-lines': () => json(200, page([orderLine])),
    'GET /api/production-plans/{id}': Array.isArray(plan) ? plan.map((one) => json(200, one)) : () => json(200, plan),
    'GET /api/production-plans/{id}/requirements': () => json(200, preview),
    'GET /api/employees/{id}': () => json(200, employee),
    'GET /api/items': () => json(200, items),
    'GET /api/purchase-requisitions': () => json(200, page([])),
  };
}
const requisition = {
  requisitionId: 9,
  requisitionNo: 'PR-2027-0009',
  departmentId: 2,
  requestedOn: '2027-01-02',
  requiredBy: '2027-01-11',
  priority: 'HIGH',
  priorityLabel: 'High',
  status: 'CANCELLED',
  statusLabel: 'Cancelled',
};

describe('the plan list', () => {
  it('shows each plan with its period and status, and keeps the status filter in the address', async () => {
    const user = userEvent.setup();
    const server = fakeApi({ 'GET /api/production-plans': () => json(200, page([summary])) });
    const { router } = renderApp(list, [Roles.Production]);

    const row = (await screen.findByRole('link', { name: 'PP-2027-0004' })).closest('tr')!;
    expect(within(row).getByText('January tables')).toBeInTheDocument();
    expect(within(row).getByText('Jan 4, 2027 – Jan 29, 2027')).toBeInTheDocument();
    expect(within(row).getByText('Draft')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'New plan' })).toBeInTheDocument();

    await user.selectOptions(screen.getByLabelText('Status'), 'Approved');

    await waitFor(() => expect(server.to('GET', '/api/production-plans')).toHaveLength(2));
    expect(server.to('GET', '/api/production-plans')[1]!.query.toString()).toBe('status=APPROVED&page=1&pageSize=50');
    expect(router.state.location.search).toBe('?status=APPROVED');
  });

  it('shows the empty state', async () => {
    fakeApi({ 'GET /api/production-plans': () => json(200, page([])) });
    renderApp(list, [Roles.Production]);

    expect(await screen.findByText('No production plans yet.')).toBeInTheDocument();
  });
});

describe('a new plan', () => {
  it('sends the name and period, then opens the plan', async () => {
    const user = userEvent.setup();
    const server = fakeApi({ 'POST /api/production-plans': () => json(201, { ...draft, lines: [] }), ...planRoutes() });
    const { router } = renderApp(`${list}/new`, [Roles.Production]);

    await user.type(await screen.findByLabelText('Name'), 'January tables');
    await user.type(screen.getByLabelText('Period starts'), '2027-01-04');
    await user.type(screen.getByLabelText('Period ends'), '2027-01-29');
    await user.click(screen.getByRole('button', { name: 'Start plan' }));

    await waitFor(() => expect(router.state.location.pathname).toBe(`${list}/4`));
    const [post] = server.writes();
    expect(post!.body).toEqual({ planName: 'January tables', periodStart: '2027-01-04', periodEnd: '2027-01-29' });
    expect(post!.headers.get('Idempotency-Key')).toBeTruthy();
  });

  it("checks what can't be sent, and sends nothing", async () => {
    const user = userEvent.setup();
    const server = fakeApi({});
    renderApp(`${list}/new`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Start plan' }));

    expect(screen.getByLabelText('Name')).toHaveAccessibleDescription(/Fill this in\./);
    expect(screen.getByLabelText('Period starts')).toHaveAccessibleDescription('Fill this in.');
    expect(server.writes()).toEqual([]);
  });
});

describe("a draft plan's page", () => {
  it('shows who made it, its lines and what approving it would need', async () => {
    fakeApi(planRoutes());
    renderApp(`${list}/4`, [Roles.Production]);

    expect(await screen.findByText('Ayşe Yılmaz (E-0002)')).toBeInTheDocument();
    const lines = screen.getByRole('region', { name: 'Lines' });
    const row = within(lines).getByText('TBL-OAK – Oak table').closest('tr')!;
    expect(within(row).getByText('SO-2027-0012')).toBeInTheDocument();
    expect(within(row).getByText('5 pcs')).toBeInTheDocument();
    expect(within(row).getByText('Jan 11, 2027')).toBeInTheDocument();

    const requirements = screen.getByRole('region', { name: 'Requirements' });
    const board = (await within(requirements).findByText('OAK-BOARD – Oak board')).closest('tr')!;
    expect(within(board).getByText('12.5 m²')).toBeInTheDocument();
    // 6 on hand, 2 of them claimed by other plans: 4 to plan with, so 8.5 to buy.
    expect(within(requirements).getByRole('columnheader', { name: 'Claimed by other plans' })).toBeInTheDocument();
    expect(within(board).getByText('6 m²')).toBeInTheDocument();
    expect(within(board).getByText('2 m²')).toBeInTheDocument();
    expect(within(board).getByText('8.5 m²')).toBeInTheDocument();
    const toAdd = within(requirements).getByRole('table', { name: 'Lines approval adds for short sub-assemblies' });
    const top = within(toAdd).getByText('TOP-OAK – Oak top').closest('tr')!;
    expect(within(top).getByText('5 pcs')).toBeInTheDocument();
  });

  it('shows why approval would be refused in place of the preview', async () => {
    fakeApi({
      ...planRoutes(),
      'GET /api/production-plans/{id}/requirements': () =>
        problem(409, 'no_bom_in_effect', 'TBL-OAK has no BOM in effect on 11 Jan 2027.'),
    });
    renderApp(`${list}/4`, [Roles.Production]);

    expect(
      await screen.findByText('Approval would be refused: TBL-OAK has no BOM in effect on 11 Jan 2027.'),
    ).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Retry' })).not.toBeInTheDocument();
  });

  it('adds a line for a customer order: the order line fills in what is left to plan', async () => {
    const user = userEvent.setup();
    const added = { ...draft, lines: [line, { ...line, planLineId: 12, lineNo: 2, itemId: 31 }] };
    const server = fakeApi({
      'POST /api/production-plans/{id}/lines': () => json(201, added),
      ...planRoutes([draft, added]),
    });
    renderApp(`${list}/4`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Add line' }));
    const dialog = screen.getByRole('dialog', { name: 'Add a line' });
    await user.selectOptions(await within(dialog).findByLabelText('Item'), 'CHR-OAK – Oak chair');
    await user.selectOptions(
      within(dialog).getByLabelText('For'),
      await within(dialog).findByRole('option', { name: 'SO-2027-0013 / line 2 · 5 pcs left' }),
    );
    expect(within(dialog).getByLabelText('Quantity')).toHaveValue('5');
    expect(within(dialog).getByLabelText('For')).toHaveAccessibleDescription(
      'Ordered 8 pcs, 5 pcs left to plan. The line starts on Jan 5, 2027 or later.',
    );
    await user.click(within(dialog).getByRole('button', { name: 'Add line' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(server.to('GET', '/api/production-plans/order-lines')[0]!.query.get('itemId')).toBe('31');
    const [post] = server.writes();
    expect(post!.path).toBe('/api/production-plans/4/lines');
    expect(post!.body).toEqual({
      itemId: 31,
      salesOrderLineId: 71,
      plannedQuantity: 5,
      plannedStartDate: '2027-01-04',
      plannedFinishDate: '2027-01-29',
    });
    expect(post!.headers.get('Idempotency-Key')).toBeTruthy();
    expect(await screen.findByText('Saved.')).toBeInTheDocument();
    expect(server.to('GET', '/api/production-plans/4/requirements').length).toBeGreaterThan(1);
  });

  it("keeps the dialog open with the API's refusal", async () => {
    const user = userEvent.setup();
    fakeApi({
      'PUT /api/production-plans/{id}/lines/{lineId}': () =>
        problem(409, 'plan_line_outside_period', 'The line must start and finish inside the plan period.'),
      ...planRoutes(),
    });
    renderApp(`${list}/4`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Change' }));
    const dialog = screen.getByRole('dialog', { name: 'Change line 1' });
    const finish = within(dialog).getByLabelText('Finishes');
    await user.clear(finish);
    await user.type(finish, '2027-02-15');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(
      await within(dialog).findByText('The line must start and finish inside the plan period.'),
    ).toBeInTheDocument();
    expect(finish).toBeEnabled();

    await user.click(within(dialog).getByRole('button', { name: 'Cancel' }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(screen.queryByText('The line must start and finish inside the plan period.')).not.toBeInTheDocument();
  });

  it('asks before removing a line', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'DELETE /api/production-plans/{id}/lines/{lineId}': () => json(200, { ...draft, lines: [] }),
      ...planRoutes([draft, { ...draft, lines: [] }]),
    });
    renderApp(`${list}/4`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Remove' }));
    await user.click(
      within(screen.getByRole('dialog', { name: 'Remove line 1?' })).getByRole('button', { name: 'Remove' }),
    );

    expect(await screen.findByText('No lines yet. Add what the plan makes.')).toBeInTheDocument();
    expect(server.writes()[0]!.path).toBe('/api/production-plans/4/lines/11');
  });

  it('asks before approving, approves with a key, and then offers Close', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'POST /api/production-plans/{id}/approve': () => json(200, approved),
      ...planRoutes([draft, approved]),
    });
    renderApp(`${list}/4`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Approve' }));
    await user.click(
      within(screen.getByRole('dialog', { name: 'Approve PP-2027-0004?' })).getByRole('button', { name: 'Approve' }),
    );

    expect(await screen.findByRole('button', { name: 'Close' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Add line' })).not.toBeInTheDocument();
    const [post] = server.writes();
    expect(post!.path).toBe('/api/production-plans/4/approve');
    expect(post!.headers.get('Idempotency-Key')).toBeTruthy();
  });

  it("shows a closed plan's withdrawn requisition, and warns about one Purchasing had approved", async () => {
    const closed = { ...approved, status: 'CLOSED', statusLabel: 'Closed' };
    const server = fakeApi({
      ...planRoutes(closed),
      'GET /api/purchase-requisitions': () => json(200, page([requisition])),
    });
    const { unmount } = renderApp(`${list}/4`, [Roles.Production]);
    const link = await screen.findByRole('link', { name: 'PR-2027-0009' });
    expect(link).toHaveAttribute('href', '/purchasing/requisitions/9');
    expect(link.closest('dd')).toHaveTextContent('PR-2027-0009 (Cancelled)');
    expect(screen.queryByText(/had already approved/)).not.toBeInTheDocument();
    expect(server.to('GET', '/api/purchase-requisitions')[0]!.query.get('productionPlanId')).toBe('4');
    unmount();

    fakeApi({
      ...planRoutes(closed),
      'GET /api/purchase-requisitions': () =>
        json(200, page([{ ...requisition, status: 'APPROVED', statusLabel: 'Approved' }])),
    });
    renderApp(`${list}/4`, [Roles.Production]);
    expect(await screen.findByText(/Purchasing had already approved PR-2027-0009/)).toBeInTheDocument();
    expect(screen.queryByText(/has ordered everything/)).not.toBeInTheDocument();
  });

  it('says on a closed plan that what Purchasing ordered is still coming, and nothing while the plan is open', async () => {
    const ordered = { ...requisition, status: 'CLOSED', statusLabel: 'Closed' };
    const show = (plan: object) => {
      fakeApi({
        ...planRoutes(plan as typeof approved),
        'GET /api/purchase-requisitions': () => json(200, page([ordered])),
      });
      return renderApp(`${list}/4`, [Roles.Production]);
    };
    const { unmount } = show({ ...approved, status: 'CLOSED', statusLabel: 'Closed' });
    expect(await screen.findByText(/Purchasing has ordered everything on PR-2027-0009/)).toBeInTheDocument();
    expect(screen.queryByText(/had already approved/)).not.toBeInTheDocument();
    unmount();

    show(approved);
    await screen.findByRole('link', { name: 'PR-2027-0009' });
    expect(screen.queryByText(/has ordered everything/)).not.toBeInTheDocument();
  });

  it("says when a plan's requisition couldn't be read, instead of showing none, and reads it again on Retry", async () => {
    const user = userEvent.setup();
    let answers = false;
    fakeApi({
      ...planRoutes(approved),
      'GET /api/purchase-requisitions': () => (answers ? json(200, page([requisition])) : json(503, {})),
    });
    renderApp(`${list}/4`, [Roles.Production]);

    const unknown = (await screen.findByText(/requisition couldn't be read/, {}, { timeout: 5000 })).closest('div')!;
    expect(screen.getByRole('button', { name: 'Close' })).toBeInTheDocument();
    answers = true;
    await user.click(within(unknown).getByRole('button', { name: 'Retry' }));

    expect(await screen.findByRole('link', { name: 'PR-2027-0009' })).toBeInTheDocument();
    expect(screen.queryByText(/requisition couldn't be read/)).not.toBeInTheDocument();
  });

  it("drops the lines' old messages once the plan is approved", async () => {
    const user = userEvent.setup();
    fakeApi({
      'DELETE /api/production-plans/{id}/lines/{lineId}': () => json(200, draft),
      'POST /api/production-plans/{id}/approve': () => json(200, approved),
      ...planRoutes([draft, draft, approved]),
    });
    renderApp(`${list}/4`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Remove' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Remove' }));
    await within(screen.getByRole('region', { name: 'Lines' })).findByText('Saved.');
    await user.click(screen.getByRole('button', { name: 'Approve' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Approve' }));

    await screen.findByRole('button', { name: 'Close' });
    expect(screen.getAllByText('Saved.')).toHaveLength(1);
    expect(within(screen.getByRole('region', { name: 'Lines' })).queryByText('Saved.')).not.toBeInTheDocument();
  });

  it("shows approval's refusal in the user's language", async () => {
    const user = userEvent.setup();
    fakeApi({
      'POST /api/production-plans/{id}/approve': () =>
        problem(409, 'no_approved_routing', 'TBL-OAK için onaylı rota yok; üretilemez.'),
      ...planRoutes(),
    });
    renderApp(`${list}/4`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Approve' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Approve' }));

    expect(await screen.findByText('TBL-OAK için onaylı rota yok; üretilemez.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Approve' })).toBeEnabled();
  });

  it('goes back to the list once the draft is deleted', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'DELETE /api/production-plans/{id}': () => json(204),
      'GET /api/production-plans': () => json(200, page([])),
      ...planRoutes(),
    });
    const { router } = renderApp(`${list}/4`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Delete' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Delete' }));

    await waitFor(() => expect(router.state.location.pathname).toBe(list));
    expect(server.writes()[0]!.path).toBe('/api/production-plans/4');
  });

  it('reopens a line save that had no clear answer, locked, and Retry sends it with the same key', async () => {
    pendingSaves.write(7, 'manufacturing.plan.4.line', {
      key: '0b7e5c1d-3f7a-4c41-8f6e-9a2b4d6c8e10',
      startedAt: '2026-12-18T10:00:00Z',
      request: {
        method: 'post',
        path: '/api/production-plans/{id}/lines',
        params: { path: { id: 4 } },
        body: {
          itemId: 31,
          salesOrderLineId: null,
          plannedQuantity: 12,
          plannedStartDate: '2027-01-18',
          plannedFinishDate: '2027-01-22',
        },
      },
    });
    const user = userEvent.setup();
    const server = fakeApi({ 'POST /api/production-plans/{id}/lines': () => json(201, draft), ...planRoutes() });
    renderApp(`${list}/4`, [Roles.Production]);

    const dialog = await screen.findByRole('dialog', { name: 'Add a line' });
    expect(within(dialog).getByLabelText('Quantity')).toHaveValue('12');
    expect(within(dialog).getByLabelText('Quantity')).toBeDisabled();
    await user.click(within(dialog).getByRole('button', { name: 'Retry' }));

    await waitFor(() => expect(server.writes()).toHaveLength(1));
    expect(server.writes()[0]!.headers.get('Idempotency-Key')).toBe('0b7e5c1d-3f7a-4c41-8f6e-9a2b4d6c8e10');
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
  });
});

describe('for Sales, who can read but not write', () => {
  it('shows the list without "New plan"', async () => {
    fakeApi({ 'GET /api/production-plans': () => json(200, page([summary])) });
    renderApp(list, [Roles.Sales]);

    expect(await screen.findByRole('link', { name: 'PP-2027-0004' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'New plan' })).not.toBeInTheDocument();
  });

  it('shows a draft with no form, no line actions and no Approve', async () => {
    fakeApi(planRoutes());
    renderApp(`${list}/4`, [Roles.Sales]);

    expect(await screen.findByText('Jan 4, 2027 – Jan 29, 2027')).toBeInTheDocument();
    expect(screen.getByText('TBL-OAK – Oak table')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Approve' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Add line' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Change' })).not.toBeInTheDocument();
    expect(screen.queryByLabelText('Name')).not.toBeInTheDocument();
  });
});

describe('approving a plan and changing it wait for each other', () => {
  const approve = () => screen.getByRole('button', { name: 'Approve' });

  /** Removes the first line, or changes it, up to sending the request. */
  async function send(change: 'remove' | 'save') {
    const user = userEvent.setup();
    const buttons = await screen.findAllByRole('button', { name: change === 'remove' ? 'Remove' : 'Change' });
    await user.click(buttons[0]!);
    expect(approve()).toBeEnabled();
    const dialog = within(screen.getByRole('dialog'));
    await user.click(dialog.getByRole('button', { name: change === 'remove' ? 'Remove' : 'Save' }));
    return user;
  }

  it.each(['remove', 'save'] as const)(
    'approving waits for a line change on its way and for its reload (%s)',
    async (change) => {
      let answer = (_: Response) => {};
      let reload = (_: Response) => {};
      const write = () => new Promise<Response>((resolve) => (answer = resolve));
      let reads = 0;
      fakeApi({
        ...planRoutes(),
        'GET /api/production-plans/{id}': () =>
          reads++ === 0 ? json(200, draft) : new Promise<Response>((resolve) => (reload = resolve)),
        'DELETE /api/production-plans/{id}/lines/{lineId}': write,
        'PUT /api/production-plans/{id}/lines/{lineId}': write,
      });
      renderApp(`${list}/4`, [Roles.Production]);
      await send(change);

      expect(await screen.findByText('Saving…')).toBeInTheDocument();
      expect(approve()).toBeDisabled();
      answer(json(200, draft));
      await waitFor(() => expect(reads).toBe(2)); // saved, and reading it again
      expect(approve()).toBeDisabled();
      reload(json(200, draft));
      await waitFor(() => expect(approve()).toBeEnabled());
    },
  );

  it.each(['remove', 'save'] as const)(
    'approving waits for a line change without a clear answer, until Retry settles it (%s)',
    async (change) => {
      const answers: Reply[] = ['no answer', json(200, draft)];
      fakeApi({
        ...planRoutes(),
        'DELETE /api/production-plans/{id}/lines/{lineId}': answers,
        'PUT /api/production-plans/{id}/lines/{lineId}': answers,
      });
      renderApp(`${list}/4`, [Roles.Production]);
      const user = await send(change);

      const retry = await screen.findByRole('button', { name: 'Retry' });
      expect(approve()).toBeDisabled();
      await user.click(retry);
      await waitFor(() => expect(approve()).toBeEnabled());
    },
  );

  it('its own form waits for an approval without a clear answer', async () => {
    const user = userEvent.setup();
    const server = fakeApi({ ...planRoutes(), 'POST /api/production-plans/{id}/approve': () => 'no answer' });
    renderApp(`${list}/4`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Approve' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Approve' }));

    expect(await screen.findByRole('button', { name: 'Retry' })).toBeInTheDocument();
    expect(screen.getByLabelText('Name')).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Save' })).toBeDisabled();
    expect(server.writes()).toHaveLength(1);
  });

  /** The first read answers at once; the next one waits for `reload`. */
  function heldReload(more: Parameters<typeof fakeApi>[0] = {}) {
    let reload = (_: Response) => {};
    let reads = 0;
    const server = fakeApi({
      ...planRoutes(),
      'GET /api/production-plans/{id}': () =>
        reads++ === 0 ? json(200, draft) : new Promise<Response>((resolve) => (reload = resolve)),
      ...more,
    });
    return { server, reload: (answer: Response) => reload(answer) };
  }
  const approved = { ...draft, status: 'APPROVED', statusLabel: 'Approved' };

  it.each(['Approve', 'Delete'])(
    'an open "%s" dialog sends nothing while the plan is being read again',
    async (name) => {
      const user = userEvent.setup();
      const { server, reload } = heldReload();
      renderApp(`${list}/4`, [Roles.Production]);
      await user.click(await screen.findByRole('button', { name }));
      const yes = within(screen.getByRole('dialog')).getByRole('button', { name });

      reconnect();
      await waitFor(() => expect(yes).toBeDisabled());
      await user.click(yes);
      reload(json(200, approved)); // someone else approved it meanwhile
      await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
      expect(server.writes()).toEqual([]);
    },
  );

  it('nothing of the draft can be sent between its approval and reading it again', async () => {
    const user = userEvent.setup();
    const { server, reload } = heldReload({ 'POST /api/production-plans/{id}/approve': () => json(200, approved) });
    renderApp(`${list}/4`, [Roles.Production]);
    await user.click(await screen.findByRole('button', { name: 'Approve' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Approve' }));

    expect(await screen.findByText('Saved.')).toBeInTheDocument();
    for (const name of ['Save', 'Add line', 'Approve', 'Delete'])
      expect(screen.getByRole('button', { name })).toBeDisabled();
    for (const button of screen.getAllByRole('button', { name: /^(Change|Remove)$/ })) expect(button).toBeDisabled();
    await user.type(screen.getByLabelText('Name'), ' again{Enter}');
    expect(server.writes()).toHaveLength(1); // the approval
    reload(json(200, approved));
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Save' })).not.toBeInTheDocument());
  });

  it('an open line dialog waits too, and keeps what was typed', async () => {
    const user = userEvent.setup();
    const { server, reload } = heldReload();
    renderApp(`${list}/4`, [Roles.Production]);
    await user.click((await screen.findAllByRole('button', { name: 'Change' }))[0]!);
    const dialog = within(screen.getByRole('dialog'));
    const quantity = dialog.getByLabelText('Quantity');

    reconnect();
    await waitFor(() => expect(dialog.getByRole('button', { name: 'Save' })).toBeDisabled());
    await user.clear(quantity);
    await user.type(quantity, '6{Enter}');
    expect(server.writes()).toEqual([]);
    reload(json(200, draft));
    await waitFor(() => expect(dialog.getByRole('button', { name: 'Save' })).toBeEnabled());
    expect(quantity).toHaveValue('6');
  });
});
