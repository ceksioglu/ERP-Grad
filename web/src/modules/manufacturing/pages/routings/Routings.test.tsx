import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page, pageOf, problem, type Call, type Reply } from '@/test/fake-api';
import { reconnect } from '@/test/reconnect';
import { renderApp } from '@/test/render';

// The routing screens, with the API's answers faked. The API's rules (MFG-1, MFG-9, one approved routing per item)
// have their own tests in tests/Erp.IntegrationTests/Manufacturing.

const items = page([
  { itemId: 30, itemCode: 'TBL-OAK', itemName: 'Oak table', unitCode: 'PIECE', unitLabel: 'pcs' },
  { itemId: 31, itemCode: 'CHR-OAK', itemName: 'Oak chair', unitCode: 'PIECE', unitLabel: 'pcs' },
]);
const center = (workCenterId: number, workCenterCode: string, workCenterName: string) => ({
  workCenterId,
  workCenterCode,
  workCenterName,
  departmentId: 1,
  capacityHoursPerDay: 8,
  hourlyRate: 400,
  isActive: true,
});
const workCenters = page([center(1, 'WC-CUT', 'Cutting shop'), center(3, 'WC-PAINT', 'Paint booth')]);
const cutting = {
  routingOperationId: 51,
  operationNo: 10,
  operationName: 'Cutting',
  workCenterId: 1,
  workCenterCode: 'WC-CUT',
  workCenterName: 'Cutting shop',
  setupMinutes: 30,
  runMinutesPerUnit: 45,
};
const sanding = {
  routingOperationId: 52,
  operationNo: 20,
  operationName: 'Sanding',
  workCenterId: 2,
  workCenterCode: 'WC-SAND',
  workCenterName: 'Sanding line',
  setupMinutes: 10,
  runMinutesPerUnit: 60.5,
};
const draft = {
  routingId: 5,
  itemId: 30,
  itemCode: 'TBL-OAK',
  itemName: 'Oak table',
  revision: 'B',
  status: 'DRAFT',
  statusLabel: 'Draft',
  operations: [cutting, sanding],
};
const approvedA = { ...draft, routingId: 4, revision: 'A', status: 'APPROVED', statusLabel: 'Approved' };
const approvedB = { ...draft, status: 'APPROVED', statusLabel: 'Approved' };
const summary = (routing: typeof draft) => ({
  routingId: routing.routingId,
  itemId: routing.itemId,
  itemCode: routing.itemCode,
  itemName: routing.itemName,
  revision: routing.revision,
  status: routing.status,
  statusLabel: routing.statusLabel,
  operationCount: routing.operations.length,
});
const list = '/manufacturing/routings';

/** The routes a routing's page reads; each routing by its id, or one answer after another. */
function routingRoutes(routing: object[] | null = null) {
  const byId = new Map<string, object>([approvedA, draft].map((one) => [`/api/routings/${one.routingId}`, one]));
  return {
    'GET /api/routings/{id}': routing
      ? routing.map((one) => json(200, one))
      : (call: Call) => json(200, byId.get(call.path)),
    'GET /api/routings': () => json(200, page([summary(approvedA), summary(draft)])),
    'GET /api/items': () => json(200, items),
    'GET /api/work-centers': () => json(200, workCenters),
  };
}

describe('the routing list', () => {
  it('shows each revision with its steps, and keeps the filters in the address', async () => {
    const user = userEvent.setup();
    const server = fakeApi(routingRoutes());
    const { router } = renderApp(list, [Roles.Production]);

    const a = (await screen.findByRole('link', { name: 'TBL-OAK / A' })).closest('tr')!;
    expect(within(a).getByRole('link')).toHaveAttribute('href', `${list}/4`);
    expect(within(a).getByText('Oak table')).toBeInTheDocument();
    expect(within(a).getByText('Approved')).toBeInTheDocument();
    expect(within(a).getByText('2')).toBeInTheDocument();

    await user.selectOptions(await screen.findByLabelText('Item'), 'TBL-OAK – Oak table');
    await user.selectOptions(screen.getByLabelText('Status'), 'Obsolete');

    await waitFor(() =>
      expect(server.to('GET', '/api/routings').at(-1)!.query.toString()).toBe(
        'itemId=30&status=OBSOLETE&page=1&pageSize=50',
      ),
    );
    expect(router.state.location.search).toBe('?itemId=30&status=OBSOLETE');
    expect(screen.getByRole('link', { name: 'New routing' })).toHaveAttribute('href', `${list}/new?itemId=30`);
  });

  it('shows the empty state', async () => {
    fakeApi({ 'GET /api/routings': () => json(200, page([])), 'GET /api/items': () => json(200, items) });
    renderApp(list, [Roles.Production]);

    expect(await screen.findByText('No routings yet.')).toBeInTheDocument();
  });
});

describe('a new routing', () => {
  it('starts with the item from the address, then opens the routing', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'POST /api/routings': () => json(201, { ...draft, operations: [] }),
      ...routingRoutes(),
    });
    const { router } = renderApp(`${list}/new?itemId=30`, [Roles.Production]);

    await screen.findByRole('option', { name: 'TBL-OAK – Oak table' });
    expect(screen.getByLabelText('Item')).toHaveValue('30');
    await user.click(screen.getByRole('button', { name: 'Start routing' }));

    await waitFor(() => expect(router.state.location.pathname).toBe(`${list}/5`));
    const [post] = server.writes();
    expect(post!.body).toEqual({ itemId: 30 });
    expect(post!.headers.get('Idempotency-Key')).toBeTruthy();
  });

  it('sends nothing without an item', async () => {
    const user = userEvent.setup();
    const server = fakeApi({ 'GET /api/items': () => json(200, items) });
    renderApp(`${list}/new`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Start routing' }));

    expect(screen.getByLabelText('Item')).toHaveAccessibleDescription(/Fill this in\./);
    expect(server.writes()).toEqual([]);
  });
});

describe("a draft routing's page", () => {
  it('shows its steps in order with their minutes added up, and the other revisions', async () => {
    fakeApi(routingRoutes());
    renderApp(`${list}/5`, [Roles.Production]);

    expect(await screen.findByRole('heading', { name: 'TBL-OAK / B · Oak table' })).toBeInTheDocument();
    const steps = screen.getByRole('region', { name: 'Steps' });
    const row = within(steps).getByText('Sanding').closest('tr')!;
    expect(within(row).getByText('WC-SAND – Sanding line')).toBeInTheDocument();
    expect(within(row).getByText('10 min')).toBeInTheDocument();
    expect(within(row).getByText('60.5 min')).toBeInTheDocument();
    expect(within(steps).getByText('In all: 40 min of setup, and 105.5 min for each unit made.')).toBeInTheDocument();

    const revisions = screen.getByRole('region', { name: 'Revisions of TBL-OAK' });
    expect(await within(revisions).findByRole('link', { name: 'A' })).toHaveAttribute('href', `${list}/4`);
    expect(within(revisions).getByText('B (this one)')).toBeInTheDocument();
  });

  it('adds a step: an empty number takes the next ten and an empty setup is none', async () => {
    const user = userEvent.setup();
    const server = fakeApi({ 'POST /api/routings/{id}/operations': () => json(201, draft), ...routingRoutes() });
    renderApp(`${list}/5`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Add step' }));
    const dialog = screen.getByRole('dialog', { name: 'Add a step' });
    await user.type(within(dialog).getByLabelText('Operation'), 'Varnishing');
    await user.selectOptions(
      within(dialog).getByLabelText('Work centre'),
      await within(dialog).findByRole('option', { name: 'WC-PAINT – Paint booth' }),
    );
    await user.type(within(dialog).getByLabelText('Run per unit'), '20');
    await user.click(within(dialog).getByRole('button', { name: 'Add step' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    const [post] = server.writes();
    expect(post!.path).toBe('/api/routings/5/operations');
    expect(post!.body).toEqual({
      operationNo: null,
      operationName: 'Varnishing',
      workCenterId: 3,
      setupMinutes: 0,
      runMinutesPerUnit: 20,
    });
    expect(post!.headers.get('Idempotency-Key')).toBeTruthy();
  });

  it('offers a work centre past the first 200', async () => {
    const user = userEvent.setup();
    const rows = Array.from({ length: 201 }, (_, index) => center(index + 1, `WC-${index + 1}`, 'Hall'));
    fakeApi({ ...routingRoutes(), 'GET /api/work-centers': (call) => json(200, pageOf(rows, call)) });
    renderApp(`${list}/5`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Add step' }));
    expect(await screen.findByRole('option', { name: 'WC-201 – Hall' })).toBeInTheDocument();
  });

  it("changes a step at a retired work centre, and keeps the dialog open with the API's refusal", async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'PUT /api/routings/{id}/operations/{operationId}': () =>
        problem(409, 'work_center_inactive', 'WC-SAND is retired; choose an active work centre.'),
      ...routingRoutes(),
    });
    renderApp(`${list}/5`, [Roles.Production]);

    await user.click((await screen.findAllByRole('button', { name: 'Change' }))[1]!);
    const dialog = screen.getByRole('dialog', { name: 'Change step 20' });
    expect(within(dialog).getByLabelText(/Number/)).toHaveValue('20');
    expect(within(dialog).getByLabelText('Work centre')).toHaveValue('2');
    expect(within(dialog).getByLabelText('Run per unit')).toHaveValue('60.5');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(await within(dialog).findByText('WC-SAND is retired; choose an active work centre.')).toBeInTheDocument();
    expect(server.writes()[0]!.body).toEqual({
      operationNo: 20,
      operationName: 'Sanding',
      workCenterId: 2,
      setupMinutes: 10,
      runMinutesPerUnit: 60.5,
    });
    expect(server.writes()[0]!.path).toBe('/api/routings/5/operations/52');
  });

  it('asks before removing a step', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'DELETE /api/routings/{id}/operations/{operationId}': () => json(200, { ...draft, operations: [cutting] }),
      ...routingRoutes([draft, { ...draft, operations: [cutting] }]),
    });
    renderApp(`${list}/5`, [Roles.Production]);

    await user.click((await screen.findAllByRole('button', { name: 'Remove' }))[0]!);
    await user.click(
      within(screen.getByRole('dialog', { name: 'Remove step 10?' })).getByRole('button', { name: 'Remove' }),
    );

    await waitFor(() => expect(screen.queryByText('Sanding')).not.toBeInTheDocument());
    expect(server.writes()[0]!.path).toBe('/api/routings/5/operations/51');
  });

  it('asks before approving, approves with a key, then offers a new revision and Make obsolete', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'POST /api/routings/{id}/approve': () => json(200, approvedB),
      ...routingRoutes([draft, approvedB]),
    });
    renderApp(`${list}/5`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Approve' }));
    const approving = screen.getByRole('dialog', { name: 'Approve TBL-OAK / B?' });
    expect(approving).toHaveTextContent('Production orders that already have its steps keep them.');
    await user.click(within(approving).getByRole('button', { name: 'Approve' }));

    await user.click(await screen.findByRole('button', { name: 'Make obsolete' }));
    // MFG-9: an unfinished order doesn't stop it.
    const retiring = screen.getByRole('dialog');
    expect(retiring).toHaveTextContent('Production orders that already have its steps keep them.');
    await user.click(within(retiring).getByRole('button', { name: 'Cancel' }));
    expect(screen.getByRole('button', { name: 'New revision' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Add step' })).not.toBeInTheDocument();
    const [post] = server.writes();
    expect(post!.path).toBe('/api/routings/5/approve');
    expect(post!.headers.get('Idempotency-Key')).toBeTruthy();
  });
});

describe("an approved routing's page", () => {
  it('starts a new revision with a key, and opens the new draft', async () => {
    const user = userEvent.setup();
    const server = fakeApi({ 'POST /api/routings/{id}/revisions': () => json(201, draft), ...routingRoutes() });
    const { router } = renderApp(`${list}/4`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'New revision' }));
    await user.click(
      within(screen.getByRole('dialog', { name: 'Start a new revision of TBL-OAK?' })).getByRole('button', {
        name: 'New revision',
      }),
    );

    await waitFor(() => expect(router.state.location.pathname).toBe(`${list}/5`));
    expect(await screen.findByRole('button', { name: 'Add step' })).toBeInTheDocument();
    const [post] = server.writes();
    expect(post!.path).toBe('/api/routings/4/revisions');
    expect(post!.headers.get('Idempotency-Key')).toBeTruthy();
  });
});

describe('for Sales, who can read but not write', () => {
  it('shows a draft with no step actions and no status actions', async () => {
    fakeApi(routingRoutes());
    renderApp(`${list}/5`, [Roles.Sales]);

    expect(await screen.findByText('WC-CUT – Cutting shop')).toBeInTheDocument();
    for (const name of ['Approve', 'Delete', 'Add step', 'Change', 'Remove', 'New revision']) {
      expect(screen.queryByRole('button', { name })).not.toBeInTheDocument();
    }
  });

  it('shows the list without "New routing"', async () => {
    fakeApi(routingRoutes());
    renderApp(list, [Roles.Sales]);

    expect(await screen.findByRole('link', { name: 'TBL-OAK / A' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'New routing' })).not.toBeInTheDocument();
  });
});

describe('approving a routing and changing it wait for each other', () => {
  const approve = () => screen.getByRole('button', { name: 'Approve' });

  /** Removes the first step, or changes it, up to sending the request. */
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
    'approving waits for a step change on its way and for its reload (%s)',
    async (change) => {
      let answer = (_: Response) => {};
      let reload = (_: Response) => {};
      const write = () => new Promise<Response>((resolve) => (answer = resolve));
      let reads = 0;
      fakeApi({
        ...routingRoutes(),
        'GET /api/routings/{id}': () =>
          reads++ === 0 ? json(200, draft) : new Promise<Response>((resolve) => (reload = resolve)),
        'DELETE /api/routings/{id}/operations/{operationId}': write,
        'PUT /api/routings/{id}/operations/{operationId}': write,
      });
      renderApp(`${list}/5`, [Roles.Production]);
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
    'approving waits for a step change without a clear answer, until Retry settles it (%s)',
    async (change) => {
      const answers: Reply[] = ['no answer', json(200, draft)];
      fakeApi({
        ...routingRoutes(),
        'DELETE /api/routings/{id}/operations/{operationId}': answers,
        'PUT /api/routings/{id}/operations/{operationId}': answers,
      });
      renderApp(`${list}/5`, [Roles.Production]);
      const user = await send(change);

      const retry = await screen.findByRole('button', { name: 'Retry' });
      expect(approve()).toBeDisabled();
      await user.click(retry);
      await waitFor(() => expect(approve()).toBeEnabled());
    },
  );

  /** The first read answers at once; the next one waits for `reload`. */
  function heldReload(more: Parameters<typeof fakeApi>[0] = {}) {
    let reload = (_: Response) => {};
    let reads = 0;
    const server = fakeApi({
      ...routingRoutes(),
      'GET /api/routings/{id}': () =>
        reads++ === 0 ? json(200, draft) : new Promise<Response>((resolve) => (reload = resolve)),
      ...more,
    });
    return { server, reload: (answer: Response) => reload(answer) };
  }

  it.each(['Approve', 'Delete'])(
    'an open "%s" dialog sends nothing while the routing is being read again',
    async (name) => {
      const user = userEvent.setup();
      const { server, reload } = heldReload();
      renderApp(`${list}/5`, [Roles.Production]);
      await user.click(await screen.findByRole('button', { name }));
      const yes = within(screen.getByRole('dialog')).getByRole('button', { name });

      reconnect();
      await waitFor(() => expect(yes).toBeDisabled());
      await user.click(yes);
      reload(json(200, approvedB)); // someone else approved it meanwhile
      await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
      expect(server.writes()).toEqual([]);
    },
  );

  it('nothing of the draft can be sent between its approval and reading it again', async () => {
    const user = userEvent.setup();
    const { server, reload } = heldReload({ 'POST /api/routings/{id}/approve': () => json(200, approvedB) });
    renderApp(`${list}/5`, [Roles.Production]);
    await user.click(await screen.findByRole('button', { name: 'Approve' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Approve' }));

    expect(await screen.findByText('Saved.')).toBeInTheDocument();
    for (const button of screen.getAllByRole('button', { name: /^(Save|Add .*|Change|Remove|Approve|Delete)$/ }))
      expect(button).toBeDisabled();
    expect(server.writes()).toHaveLength(1); // the approval
    reload(json(200, approvedB));
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Approve' })).not.toBeInTheDocument());
  });

  it('an open step dialog waits too, and keeps what was typed', async () => {
    const user = userEvent.setup();
    const { server, reload } = heldReload();
    renderApp(`${list}/5`, [Roles.Production]);
    await user.click((await screen.findAllByRole('button', { name: 'Change' }))[0]!);
    const dialog = within(screen.getByRole('dialog'));
    const field = dialog.getByLabelText('Run per unit');

    reconnect();
    await waitFor(() => expect(dialog.getByRole('button', { name: 'Save' })).toBeDisabled());
    await user.clear(field);
    await user.type(field, '6{Enter}');
    expect(server.writes()).toEqual([]);
    reload(json(200, draft));
    await waitFor(() => expect(dialog.getByRole('button', { name: 'Save' })).toBeEnabled());
    expect(field).toHaveValue('6');
  });
});
