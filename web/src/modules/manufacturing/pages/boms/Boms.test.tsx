import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page, pageOf, problem, type Call, type Reply } from '@/test/fake-api';
import { reconnect } from '@/test/reconnect';
import { renderApp } from '@/test/render';

// The BOM screens, with the API's answers faked. The API's rules (MFG-1 to MFG-4, MFG-9) have their own tests in
// tests/Erp.IntegrationTests/Manufacturing.

const item = (itemId: number, itemCode: string, itemName: string, unitLabel: string, roles: object) => ({
  itemId,
  itemCode,
  itemName,
  unitCode: unitLabel.toUpperCase(),
  unitLabel,
  isManufacturable: false,
  isConsumable: false,
  isActive: true,
  ...roles,
});
const allItems = [
  item(30, 'TBL-OAK', 'Oak table', 'pcs', { isManufacturable: true }),
  item(50, 'OAK-BOARD', 'Oak board', 'm³', { isConsumable: true }),
  item(51, 'SCREWS', 'Screws', 'pack', { isConsumable: true }),
  item(52, 'VARNISH', 'Varnish', 'L', { isConsumable: true }),
  item(53, 'LEG-OAK', 'Oak leg', 'pcs', { isManufacturable: true, isConsumable: true }),
  item(54, 'LABEL', 'Label', 'pcs', {}),
];

/** /api/items as the API answers it: the manufacturable ones when asked for them. */
function items(call: Call) {
  const manufacturable = call.query.get('manufacturable') === 'true';
  return json(200, page(allItems.filter((one) => !manufacturable || one.isManufacturable)));
}

const board = {
  bomLineId: 71,
  lineNo: 1,
  componentItemId: 50,
  componentCode: 'OAK-BOARD',
  componentName: 'Oak board',
  unitCode: 'M3',
  unitLabel: 'm³',
  quantityPer: 0.0095,
  scrapPercent: 8,
};
const legs = {
  bomLineId: 72,
  lineNo: 2,
  componentItemId: 53,
  componentCode: 'LEG-OAK',
  componentName: 'Oak leg',
  unitCode: 'PIECE',
  unitLabel: 'pcs',
  quantityPer: 8,
  scrapPercent: 0,
};
const draft = {
  bomId: 7,
  itemId: 30,
  itemCode: 'TBL-OAK',
  itemName: 'Oak table',
  revision: 'B',
  status: 'DRAFT',
  statusLabel: 'Draft',
  baseQuantity: 2,
  effectiveFrom: '2027-01-04',
  effectiveTo: null as string | null,
  approvedBy: null as number | null,
  lines: [board, legs],
};
const approvedA = {
  ...draft,
  bomId: 6,
  revision: 'A',
  status: 'APPROVED',
  statusLabel: 'Approved',
  baseQuantity: 1,
  effectiveFrom: '2026-01-01',
  effectiveTo: '2027-01-03',
  approvedBy: 2,
  lines: [{ ...board, quantityPer: 0.005 }],
};
const approvedB = { ...draft, status: 'APPROVED', statusLabel: 'Approved', approvedBy: 2 };
const summary = (bom: typeof draft) => ({
  bomId: bom.bomId,
  itemId: bom.itemId,
  itemCode: bom.itemCode,
  itemName: bom.itemName,
  revision: bom.revision,
  status: bom.status,
  statusLabel: bom.statusLabel,
  baseQuantity: bom.baseQuantity,
  effectiveFrom: bom.effectiveFrom,
  effectiveTo: bom.effectiveTo,
  lineCount: bom.lines.length,
});
const employee = {
  employeeId: 2,
  employeeNo: 'E-0002',
  firstName: 'Ayşe',
  lastName: 'Yılmaz',
  email: null,
  phone: null,
  isActive: true,
};
const list = '/manufacturing/boms';

/** The routes a BOM's page reads; each BOM by its id, or one answer after another. */
function bomRoutes(bom: object | object[] = draft) {
  const byId = new Map<string, object>([approvedA, draft].map((one) => [`/api/boms/${one.bomId}`, one]));
  return {
    'GET /api/boms/{id}': Array.isArray(bom)
      ? bom.map((one) => json(200, one))
      : (call: Call) =>
          json(200, call.path === `/api/boms/${(bom as { bomId: number }).bomId}` ? bom : byId.get(call.path)),
    'GET /api/boms': () => json(200, page([summary(approvedA), summary(draft)])),
    'GET /api/items': items,
    'GET /api/employees/{id}': () => json(200, employee),
  };
}

describe('the BOM list', () => {
  it('shows each revision with the days it is in effect, and keeps the filters in the address', async () => {
    const user = userEvent.setup();
    const server = fakeApi(bomRoutes());
    const { router } = renderApp(list, [Roles.Production]);

    const a = (await screen.findByRole('link', { name: 'TBL-OAK / A' })).closest('tr')!;
    expect(within(a).getByRole('link')).toHaveAttribute('href', `${list}/6`);
    expect(within(a).getByText('Oak table')).toBeInTheDocument();
    expect(within(a).getByText('Approved')).toBeInTheDocument();
    expect(within(a).getByText('Jan 1, 2026 – Jan 3, 2027')).toBeInTheDocument();
    const b = screen.getByRole('link', { name: 'TBL-OAK / B' }).closest('tr')!;
    expect(within(b).getByText('From Jan 4, 2027')).toBeInTheDocument();
    expect(await within(b).findByText('2 pcs')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'New BOM' })).toHaveAttribute('href', `${list}/new`);

    await user.selectOptions(screen.getByLabelText('Item'), 'TBL-OAK – Oak table');
    await user.selectOptions(screen.getByLabelText('Status'), 'Draft');
    await user.type(screen.getByLabelText(/In effect on/), '2027-01-10');

    await waitFor(() =>
      expect(server.to('GET', '/api/boms').at(-1)!.query.toString()).toBe(
        'itemId=30&status=DRAFT&effectiveOn=2027-01-10&page=1&pageSize=50',
      ),
    );
    expect(router.state.location.search).toBe('?itemId=30&status=DRAFT&effectiveOn=2027-01-10');
    expect(screen.getByRole('link', { name: 'New BOM' })).toHaveAttribute('href', `${list}/new?itemId=30`);
  });

  it('shows the empty state', async () => {
    fakeApi({ 'GET /api/boms': () => json(200, page([])), 'GET /api/items': items });
    renderApp(list, [Roles.Production]);

    expect(await screen.findByText('No bills of materials yet.')).toBeInTheDocument();
  });
});

describe('a new BOM', () => {
  it('starts with the item from the address, leaves the first day to the API, then opens the BOM', async () => {
    const user = userEvent.setup();
    const server = fakeApi({ 'POST /api/boms': () => json(201, { ...draft, lines: [] }), ...bomRoutes() });
    const { router } = renderApp(`${list}/new?itemId=30`, [Roles.Production]);

    await screen.findByRole('option', { name: 'TBL-OAK – Oak table' });
    expect(screen.getByLabelText('Item')).toHaveValue('30');
    const base = screen.getByLabelText('Base quantity');
    expect(base).toHaveValue('1');
    expect(base).toHaveAccessibleDescription('How many of the item the component quantities make, in pcs.');
    await user.clear(base);
    await user.type(base, '2');
    await user.click(screen.getByRole('button', { name: 'Start BOM' }));

    await waitFor(() => expect(router.state.location.pathname).toBe(`${list}/7`));
    const [post] = server.writes();
    expect(post!.body).toEqual({ itemId: 30, baseQuantity: 2, effectiveFrom: null, effectiveTo: null });
    expect(post!.headers.get('Idempotency-Key')).toBeTruthy();
  });

  it("checks what can't be sent, and sends nothing", async () => {
    const user = userEvent.setup();
    const server = fakeApi({ 'GET /api/items': items });
    renderApp(`${list}/new`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Start BOM' }));

    expect(screen.getByLabelText('Item')).toHaveAccessibleDescription(/Fill this in\./);
    expect(server.writes()).toEqual([]);
  });
});

describe("a draft BOM's page", () => {
  it('shows its components with every decimal, what one unit takes, and the other revisions', async () => {
    fakeApi(bomRoutes());
    renderApp(`${list}/7`, [Roles.Production]);

    expect(await screen.findByRole('heading', { name: 'TBL-OAK / B · Oak table' })).toBeInTheDocument();
    expect(screen.getByLabelText('Base quantity')).toHaveValue('2');
    expect(screen.getByLabelText('In effect from')).toHaveValue('2027-01-04');

    const components = screen.getByRole('region', { name: 'Components' });
    expect(
      await within(components).findByText(
        'Quantities are for 2 pcs of the item. The last column is what one unit takes, scrap included.',
      ),
    ).toBeInTheDocument();
    const boardRow = within(components).getByText('OAK-BOARD – Oak board').closest('tr')!;
    expect(within(boardRow).getByText('0.0095 m³')).toBeInTheDocument();
    expect(within(boardRow).getByText('8%')).toBeInTheDocument();
    expect(within(boardRow).getByText('0.0051 m³')).toBeInTheDocument(); // 0.0095 × 1.08 / 2
    const legRow = within(components).getByText('LEG-OAK – Oak leg').closest('tr')!;
    expect(within(legRow).getByText('8 pcs')).toBeInTheDocument();
    expect(within(legRow).getByText('4 pcs')).toBeInTheDocument();

    const revisions = screen.getByRole('region', { name: 'Revisions of TBL-OAK' });
    expect(await within(revisions).findByRole('link', { name: 'A' })).toHaveAttribute('href', `${list}/6`);
    expect(within(revisions).getByText('B (this one)')).not.toHaveAttribute('href');
  });

  it('changes a line without rounding its quantity', async () => {
    const user = userEvent.setup();
    const server = fakeApi({ 'PUT /api/boms/{id}/lines/{lineId}': () => json(200, draft), ...bomRoutes() });
    renderApp(`${list}/7`, [Roles.Production]);

    await user.click((await screen.findAllByRole('button', { name: 'Change' }))[0]!);
    const dialog = screen.getByRole('dialog', { name: 'Change line 1' });
    expect(within(dialog).getByLabelText('Quantity')).toHaveValue('0.0095');
    const scrap = within(dialog).getByLabelText(/Scrap/);
    expect(scrap).toHaveValue('8');
    await user.clear(scrap);
    await user.type(scrap, '10');
    expect(scrap).toHaveAccessibleDescription(/One unit of the item takes 0\.0052 m³\./);
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    const [put] = server.writes();
    expect(put!.path).toBe('/api/boms/7/lines/71');
    expect(put!.body).toEqual({ componentItemId: 50, quantityPer: 0.0095, scrapPercent: 10 });
  });

  it('offers only active, consumable items that are not on it yet, and adds one with no scrap', async () => {
    const user = userEvent.setup();
    const server = fakeApi({ 'POST /api/boms/{id}/lines': () => json(201, draft), ...bomRoutes() });
    renderApp(`${list}/7`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Add component' }));
    const dialog = screen.getByRole('dialog', { name: 'Add a component' });
    await within(dialog).findByRole('option', { name: 'SCREWS – Screws' });
    const offered = within(dialog)
      .getAllByRole('option')
      .map((option) => option.textContent);
    expect(offered).toEqual(['Choose a component', 'SCREWS – Screws', 'VARNISH – Varnish']);

    await user.selectOptions(within(dialog).getByLabelText('Component'), 'SCREWS – Screws');
    await user.type(within(dialog).getByLabelText('Quantity'), '0.5');
    expect(within(dialog).getByLabelText(/Scrap/)).toHaveAccessibleDescription(
      /One unit of the item takes 0\.25 pack\./,
    );
    await user.click(within(dialog).getByRole('button', { name: 'Add component' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    const [post] = server.writes();
    expect(post!.path).toBe('/api/boms/7/lines');
    expect(post!.body).toEqual({ componentItemId: 51, quantityPer: 0.5, scrapPercent: 0 });
    expect(await screen.findByText('Saved.')).toBeInTheDocument();
  });

  it('offers a component past the first 200 items', async () => {
    const user = userEvent.setup();
    const others = Array.from({ length: 200 }, (_, index) => item(100 + index, `A-${index}`, 'Other', 'pcs', {}));
    const rows = [...others, item(400, 'WAX', 'Wax', 'kg', { isConsumable: true })];
    fakeApi({ ...bomRoutes(), 'GET /api/items': (call) => json(200, pageOf(rows, call)) });
    renderApp(`${list}/7`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Add component' }));
    expect(await screen.findByRole('option', { name: 'WAX – Wax' })).toBeInTheDocument();
  });

  it("keeps the dialog open with the API's refusal", async () => {
    const user = userEvent.setup();
    fakeApi({
      'POST /api/boms/{id}/lines': () =>
        problem(409, 'bom_cycle', 'TBL-OAK is made from VARNISH, which is made from TBL-OAK.'),
      ...bomRoutes(),
    });
    renderApp(`${list}/7`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Add component' }));
    const dialog = screen.getByRole('dialog', { name: 'Add a component' });
    await user.selectOptions(
      within(dialog).getByLabelText('Component'),
      await within(dialog).findByRole('option', { name: 'VARNISH – Varnish' }),
    );
    await user.type(within(dialog).getByLabelText('Quantity'), '0.2');
    await user.click(within(dialog).getByRole('button', { name: 'Add component' }));

    expect(
      await within(dialog).findByText('TBL-OAK is made from VARNISH, which is made from TBL-OAK.'),
    ).toBeInTheDocument();
    expect(within(dialog).getByLabelText('Quantity')).toBeEnabled();
  });

  it('saves the base quantity and the days it is in effect', async () => {
    const user = userEvent.setup();
    const server = fakeApi({ 'PUT /api/boms/{id}': () => json(200, draft), ...bomRoutes() });
    renderApp(`${list}/7`, [Roles.Production]);

    const base = await screen.findByLabelText('Base quantity');
    await user.clear(base);
    await user.type(base, '4');
    await user.type(screen.getByLabelText(/In effect until/), '2027-06-30');
    await user.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(server.writes()).toHaveLength(1));
    expect(server.writes()[0]!.path).toBe('/api/boms/7');
    expect(server.writes()[0]!.body).toEqual({
      baseQuantity: 4,
      effectiveFrom: '2027-01-04',
      effectiveTo: '2027-06-30',
    });
  });

  it('asks before approving, approves with a key, then offers a new revision and Make obsolete', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'POST /api/boms/{id}/approve': () => json(200, approvedB),
      ...bomRoutes([draft, approvedB]),
    });
    renderApp(`${list}/7`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Approve' }));
    await user.click(
      within(screen.getByRole('dialog', { name: 'Approve TBL-OAK / B?' })).getByRole('button', { name: 'Approve' }),
    );

    expect(await screen.findByRole('button', { name: 'Make obsolete' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'New revision' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Add component' })).not.toBeInTheDocument();
    expect(screen.queryByLabelText('Base quantity')).not.toBeInTheDocument();
    expect(await screen.findByText('Ayşe Yılmaz (E-0002)')).toBeInTheDocument();
    const [post] = server.writes();
    expect(post!.path).toBe('/api/boms/7/approve');
    expect(post!.headers.get('Idempotency-Key')).toBeTruthy();
  });

  it('goes back to the list once the draft is deleted', async () => {
    const user = userEvent.setup();
    const server = fakeApi({ 'DELETE /api/boms/{id}': () => json(204), ...bomRoutes() });
    const { router } = renderApp(`${list}/7`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Delete' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Delete' }));

    await waitFor(() => expect(router.state.location.pathname).toBe(list));
    expect(server.writes()[0]!.path).toBe('/api/boms/7');
  });
});

describe("an approved BOM's page", () => {
  it('starts a new revision with a key, and opens the new draft', async () => {
    const user = userEvent.setup();
    const server = fakeApi({ 'POST /api/boms/{id}/revisions': () => json(201, draft), ...bomRoutes(approvedA) });
    const { router } = renderApp(`${list}/6`, [Roles.Production]);

    expect(await screen.findByText('Jan 1, 2026 – Jan 3, 2027', { selector: 'dd' })).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'New revision' }));
    await user.click(
      within(screen.getByRole('dialog', { name: 'Start a new revision of TBL-OAK?' })).getByRole('button', {
        name: 'New revision',
      }),
    );

    await waitFor(() => expect(router.state.location.pathname).toBe(`${list}/7`));
    expect(await screen.findByRole('heading', { name: 'TBL-OAK / B · Oak table' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Add component' })).toBeInTheDocument();
    const [post] = server.writes();
    expect(post!.path).toBe('/api/boms/6/revisions');
    expect(post!.body).toEqual({ effectiveFrom: null, effectiveTo: null });
    expect(post!.headers.get('Idempotency-Key')).toBeTruthy();
  });

  it('shows why making it obsolete is refused', async () => {
    const user = userEvent.setup();
    fakeApi({
      'POST /api/boms/{id}/obsolete': () =>
        problem(409, 'bom_in_use', 'UE-2027-0003 still uses TBL-OAK revision A; finish or cancel it first.'),
      ...bomRoutes(approvedA),
    });
    renderApp(`${list}/6`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Make obsolete' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Make obsolete' }));

    expect(
      await screen.findByText('UE-2027-0003 still uses TBL-OAK revision A; finish or cancel it first.'),
    ).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Make obsolete' })).toBeEnabled();
  });
});

describe('for Sales, who can read but not write', () => {
  it('shows the list without "New BOM"', async () => {
    fakeApi(bomRoutes());
    renderApp(list, [Roles.Sales]);

    expect(await screen.findByRole('link', { name: 'TBL-OAK / A' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'New BOM' })).not.toBeInTheDocument();
  });

  it('shows a draft with no form, no line actions and no status actions', async () => {
    fakeApi(bomRoutes());
    renderApp(`${list}/7`, [Roles.Sales]);

    expect(await screen.findByText('From Jan 4, 2027', { selector: 'dd' })).toBeInTheDocument();
    expect(screen.getByText('OAK-BOARD – Oak board')).toBeInTheDocument();
    for (const name of ['Approve', 'Delete', 'Add component', 'Change', 'New revision']) {
      expect(screen.queryByRole('button', { name })).not.toBeInTheDocument();
    }
    expect(screen.queryByLabelText('Base quantity')).not.toBeInTheDocument();
  });
});

describe('approving a BOM and changing it wait for each other', () => {
  const approve = () => screen.getByRole('button', { name: 'Approve' });

  /** Removes the first component, or changes it, up to sending the request. */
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
    'approving waits for a component change on its way and for its reload (%s)',
    async (change) => {
      let answer = (_: Response) => {};
      let reload = (_: Response) => {};
      const write = () => new Promise<Response>((resolve) => (answer = resolve));
      let reads = 0;
      fakeApi({
        ...bomRoutes(),
        'GET /api/boms/{id}': () =>
          reads++ === 0 ? json(200, draft) : new Promise<Response>((resolve) => (reload = resolve)),
        'DELETE /api/boms/{id}/lines/{lineId}': write,
        'PUT /api/boms/{id}/lines/{lineId}': write,
      });
      renderApp(`${list}/7`, [Roles.Production]);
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
    'approving waits for a component change without a clear answer, until Retry settles it (%s)',
    async (change) => {
      const answers: Reply[] = ['no answer', json(200, draft)];
      fakeApi({
        ...bomRoutes(),
        'DELETE /api/boms/{id}/lines/{lineId}': answers,
        'PUT /api/boms/{id}/lines/{lineId}': answers,
      });
      renderApp(`${list}/7`, [Roles.Production]);
      const user = await send(change);

      const retry = await screen.findByRole('button', { name: 'Retry' });
      expect(approve()).toBeDisabled();
      await user.click(retry);
      await waitFor(() => expect(approve()).toBeEnabled());
    },
  );

  it('its own form waits for an approval without a clear answer', async () => {
    const user = userEvent.setup();
    const server = fakeApi({ ...bomRoutes(), 'POST /api/boms/{id}/approve': () => 'no answer' });
    renderApp(`${list}/7`, [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Approve' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Approve' }));

    expect(await screen.findByRole('button', { name: 'Retry' })).toBeInTheDocument();
    expect(screen.getByLabelText('Base quantity')).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Save' })).toBeDisabled();
    expect(server.writes()).toHaveLength(1);
  });

  /** The first read answers at once; the next one waits for `reload`. */
  function heldReload(more: Parameters<typeof fakeApi>[0] = {}) {
    let reload = (_: Response) => {};
    let reads = 0;
    const server = fakeApi({
      ...bomRoutes(),
      'GET /api/boms/{id}': () =>
        reads++ === 0 ? json(200, draft) : new Promise<Response>((resolve) => (reload = resolve)),
      ...more,
    });
    return { server, reload: (answer: Response) => reload(answer) };
  }

  it.each(['Approve', 'Delete'])(
    'an open "%s" dialog sends nothing while the BOM is being read again',
    async (name) => {
      const user = userEvent.setup();
      const { server, reload } = heldReload();
      renderApp(`${list}/7`, [Roles.Production]);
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
    const { server, reload } = heldReload({ 'POST /api/boms/{id}/approve': () => json(200, approvedB) });
    renderApp(`${list}/7`, [Roles.Production]);
    await user.click(await screen.findByRole('button', { name: 'Approve' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Approve' }));

    expect(await screen.findByText('Saved.')).toBeInTheDocument();
    for (const button of screen.getAllByRole('button', { name: /^(Save|Add .*|Change|Remove|Approve|Delete)$/ }))
      expect(button).toBeDisabled();
    await user.type(screen.getByLabelText('Base quantity'), '{Enter}');
    expect(server.writes()).toHaveLength(1); // the approval
    reload(json(200, approvedB));
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Approve' })).not.toBeInTheDocument());
  });

  it('an open component dialog waits too, and keeps what was typed', async () => {
    const user = userEvent.setup();
    const { server, reload } = heldReload();
    renderApp(`${list}/7`, [Roles.Production]);
    await user.click((await screen.findAllByRole('button', { name: 'Change' }))[0]!);
    const dialog = within(screen.getByRole('dialog'));
    const field = dialog.getByLabelText('Quantity');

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
