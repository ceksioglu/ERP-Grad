import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page, problem } from '@/test/fake-api';
import { renderApp } from '@/test/render';

// The stock screens, with the API's answers faked. The API's rules (INV-1 to INV-8) have their own tests in
// tests/Erp.IntegrationTests/Inventory.

const locations = page([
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
    locationCode: 'WH-02',
    locationName: 'Old store',
    locationType: 'STORE',
    locationTypeLabel: 'Store',
    isActive: false,
  },
]);
const items = page([
  { itemId: 50, itemCode: 'OAK-BOARD', itemName: 'Oak board', unitCode: 'M2', unitLabel: 'm²', isActive: true },
  {
    itemId: 60,
    itemCode: 'TBL-OAK',
    itemName: 'Oak table',
    unitCode: 'PIECE',
    unitLabel: 'pcs',
    isSerialized: true,
    isActive: true,
  },
]);
const categories = [
  { categoryCode: 'RAW', categoryLabel: 'Raw material' },
  { categoryCode: 'FINISHED', categoryLabel: 'Finished goods' },
];
const boards = {
  locationId: 1,
  locationCode: 'WH-01',
  itemId: 50,
  itemCode: 'OAK-BOARD',
  itemName: 'Oak board',
  unitCode: 'M2',
  unitLabel: 'm²',
  quantity: 12.5,
};
const issue = {
  movementId: 12,
  movementType: 'PROD_ISSUE',
  movementTypeLabel: 'Issue to production',
  direction: 'OUT',
  locationId: 1,
  locationCode: 'WH-01',
  itemId: 50,
  itemCode: 'OAK-BOARD',
  itemName: 'Oak board',
  unitCode: 'M2',
  unitLabel: 'm²',
  quantity: 3,
  movedOn: '2026-12-14',
  recordedById: 3,
  recordedByNo: 'E-0003',
  recordedByName: 'Mustafa Çelik',
  recordedAt: '2026-12-14T09:30:00Z',
  reason: null,
  reversesMovementId: null,
  reversedByMovementId: 13,
};
const reversal = {
  ...issue,
  movementId: 13,
  movementType: 'REVERSAL_IN',
  movementTypeLabel: 'Reversal of stock out',
  direction: 'IN',
  movedOn: '2026-12-15',
  reason: 'Issued twice',
  reversesMovementId: 12,
  reversedByMovementId: null,
};
const filters = {
  'GET /api/stock-locations': () => json(200, locations),
  'GET /api/items': () => json(200, items),
  'GET /api/item-categories': () => json(200, categories),
};

describe('stock on hand', () => {
  it('shows what each location holds, and links each row to its movements', async () => {
    fakeApi({ 'GET /api/stock/balances': () => json(200, page([boards])), ...filters });
    renderApp('/inventory/stock', [Roles.Production]);

    const table = await screen.findByRole('table', { name: 'Stock on hand' });
    const row = within(table).getByText('OAK-BOARD – Oak board').closest('tr')!;
    expect(within(row).getByText('WH-01')).toBeInTheDocument();
    expect(within(row).getByText('12.5 m²')).toBeInTheDocument();
    expect(within(row).getByRole('link', { name: 'Movements of OAK-BOARD at WH-01' })).toHaveAttribute(
      'href',
      '/inventory/movements?itemId=50&locationId=1',
    );
  });

  it('offers a count of each row to those who write stock, but not of serial-numbered items or at retired locations', async () => {
    const table = { ...boards, itemId: 60, itemCode: 'TBL-OAK', itemName: 'Oak table', unitLabel: 'pcs', quantity: 2 };
    const retired = { ...boards, locationId: 2, locationCode: 'WH-02' };
    fakeApi({ 'GET /api/stock/balances': () => json(200, page([boards, table, retired])), ...filters });
    renderApp('/inventory/stock', [Roles.Production]);

    expect(await screen.findByRole('link', { name: 'Count OAK-BOARD at WH-01' })).toHaveAttribute(
      'href',
      '/inventory/count?locationId=1&itemId=50',
    );
    expect(screen.getAllByRole('link', { name: /^Count .* at / })).toHaveLength(1);
  });

  it('offers no count until the items are known, so never one of a serial-numbered item', async () => {
    const table = { ...boards, itemId: 60, itemCode: 'TBL-OAK', itemName: 'Oak table', unitLabel: 'pcs', quantity: 2 };
    fakeApi({
      ...filters,
      'GET /api/stock/balances': () => json(200, page([boards, table])),
      'GET /api/items': ['never'],
    });
    renderApp('/inventory/stock', [Roles.Production]);

    await screen.findByRole('link', { name: 'Movements of TBL-OAK at WH-01' });
    await screen.findByRole('option', { name: 'WH-01 – Main warehouse' }); // the locations are in
    expect(screen.queryByRole('link', { name: /^Count .* at / })).not.toBeInTheDocument();
  });

  it('offers no count to those who only read stock', async () => {
    fakeApi({ 'GET /api/stock/balances': () => json(200, page([boards])), ...filters });
    renderApp('/inventory/stock', [Roles.Sales]);

    await screen.findByRole('link', { name: 'Movements of OAK-BOARD at WH-01' });
    expect(screen.queryByRole('link', { name: /^Count .* at / })).not.toBeInTheDocument();
  });

  it('filters by location, a past day and zero balances, and keeps the filters in the address', async () => {
    const user = userEvent.setup();
    const server = fakeApi({ 'GET /api/stock/balances': () => json(200, page([boards])), ...filters });
    const { router } = renderApp('/inventory/stock', [Roles.Production]);

    await screen.findByRole('table', { name: 'Stock on hand' });
    await user.selectOptions(
      screen.getByLabelText('Location'),
      await screen.findByRole('option', { name: 'WH-02 – Old store' }),
    );
    await user.type(screen.getByLabelText(/On date/), '2026-12-01');
    await user.click(screen.getByLabelText('Show items with none left'));

    await waitFor(() =>
      expect(server.to('GET', '/api/stock/balances').at(-1)!.query.toString()).toBe(
        'locationId=2&onDate=2026-12-01&includeZero=true&page=1&pageSize=50',
      ),
    );
    expect(router.state.location.search).toBe('?locationId=2&onDate=2026-12-01&includeZero=true');
    expect(await screen.findByRole('columnheader', { name: 'On hand on Dec 1, 2026' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Movements of OAK-BOARD at WH-01' })).toHaveAttribute(
      'href',
      '/inventory/movements?itemId=50&locationId=1&to=2026-12-01',
    );
  });

  it("hides today's rows while a past day's balance loads, and shows that day's once it arrives", async () => {
    const user = userEvent.setup();
    let answer: (reply: Response) => void = () => {};
    const slow = new Promise<Response>((resolve) => (answer = resolve));
    fakeApi({
      'GET /api/stock/balances': (call) =>
        call.query.get('onDate') === '2026-12-18' ? slow : json(200, page([{ ...boards, quantity: 11 }])),
      ...filters,
    });
    renderApp('/inventory/stock', [Roles.Production]);

    expect(await screen.findByText('11 m²')).toBeInTheDocument();
    await user.type(screen.getByLabelText(/On date/), '2026-12-18');

    // The answer for the 18th hasn't come: no row and no link, neither under the new heading nor anywhere.
    expect(await screen.findByText('Loading…')).toBeInTheDocument();
    expect(screen.queryByText('11 m²')).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Movements of OAK-BOARD at WH-01' })).not.toBeInTheDocument();

    answer(json(200, page([{ ...boards, quantity: 7 }])));
    expect(await screen.findByRole('columnheader', { name: 'On hand on Dec 18, 2026' })).toBeInTheDocument();
    expect(screen.getByText('7 m²')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Movements of OAK-BOARD at WH-01' })).toHaveAttribute(
      'href',
      '/inventory/movements?itemId=50&locationId=1&to=2026-12-18',
    );
  });

  it('keeps the current page on screen while the next page of the same list loads', async () => {
    const user = userEvent.setup();
    let answer: (reply: Response) => void = () => {};
    const slow = new Promise<Response>((resolve) => (answer = resolve));
    const second = { ...boards, itemId: 60, itemCode: 'TBL-OAK', itemName: 'Oak table', quantity: 2 };
    fakeApi({
      'GET /api/stock/balances': (call) =>
        call.query.get('page') === '2' ? slow : json(200, page([boards], 51, 1, 50)),
      ...filters,
    });
    renderApp('/inventory/stock', [Roles.Production]);

    await screen.findByText('12.5 m²');
    await user.click(screen.getByRole('button', { name: /next/i }));
    expect(screen.getByText('12.5 m²')).toBeInTheDocument();

    answer(json(200, page([second], 51, 2, 50)));
    expect(await screen.findByText('2 m²')).toBeInTheDocument();
    expect(screen.queryByText('12.5 m²')).not.toBeInTheDocument();
  });

  it('shows the empty state', async () => {
    fakeApi({ 'GET /api/stock/balances': () => json(200, page([])), ...filters });
    renderApp('/inventory/stock', [Roles.Production]);

    expect(await screen.findByText('No stock on hand.')).toBeInTheDocument();
  });
});

describe('stock movements', () => {
  it('shows each movement with its signed quantity and its reversal, the newest first', async () => {
    fakeApi({ 'GET /api/stock/movements': () => json(200, page([reversal, issue])), ...filters });
    renderApp('/inventory/movements', [Roles.Production]);

    const out = (await screen.findByRole('link', { name: '#12' })).closest('tr')!;
    expect(within(out).getByText('Issue to production')).toBeInTheDocument();
    expect(within(out).getByText('−3 m²')).toBeInTheDocument();
    expect(within(out).getByText('Mustafa Çelik')).toBeInTheDocument();
    expect(within(out).getByRole('link', { name: 'Reversed by #13' })).toHaveAttribute(
      'href',
      '/inventory/movements/13',
    );
    const back = screen.getByRole('link', { name: '#13' }).closest('tr')!;
    expect(within(back).getByText('+3 m²')).toBeInTheDocument();
    expect(within(back).getByRole('link', { name: 'Reverses #12' })).toHaveAttribute('href', '/inventory/movements/12');
  });

  it('takes its filters from the address, and filters by type', async () => {
    const user = userEvent.setup();
    const server = fakeApi({ 'GET /api/stock/movements': () => json(200, page([issue])), ...filters });
    const { router } = renderApp('/inventory/movements?itemId=50&locationId=1', [Roles.Production]);

    await screen.findByRole('link', { name: '#12' });
    expect(server.to('GET', '/api/stock/movements')[0]!.query.toString()).toBe(
      'itemId=50&locationId=1&page=1&pageSize=50',
    );
    await user.selectOptions(screen.getByLabelText('Type'), 'Issue to production');

    await waitFor(() =>
      expect(server.to('GET', '/api/stock/movements').at(-1)!.query.get('movementType')).toBe('PROD_ISSUE'),
    );
    expect(router.state.location.search).toBe('?itemId=50&locationId=1&movementType=PROD_ISSUE');
  });

  it("hides the old rows while a new filter's movements load", async () => {
    const user = userEvent.setup();
    let answer: (reply: Response) => void = () => {};
    const slow = new Promise<Response>((resolve) => (answer = resolve));
    fakeApi({
      'GET /api/stock/movements': (call) =>
        call.query.get('movementType') === 'REVERSAL_IN' ? slow : json(200, page([reversal, issue])),
      ...filters,
    });
    renderApp('/inventory/movements', [Roles.Production]);

    await screen.findByRole('link', { name: '#12' });
    await user.selectOptions(screen.getByLabelText('Type'), 'Reversal of stock out');

    expect(await screen.findByText('Loading…')).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: '#12' })).not.toBeInTheDocument();

    answer(json(200, page([reversal])));
    expect(await screen.findByRole('link', { name: '#13' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: '#12' })).not.toBeInTheDocument();
  });

  it('shows the empty state for filters that match nothing', async () => {
    fakeApi({ 'GET /api/stock/movements': () => json(200, page([])), ...filters });
    renderApp('/inventory/movements?movementType=SALE_RETURN', [Roles.Production]);

    expect(await screen.findByText('Nothing matches these filters.')).toBeInTheDocument();
  });
});

describe('one movement', () => {
  it('shows who recorded it, why, and what it reverses', async () => {
    fakeApi({ 'GET /api/stock/movements/{id}': () => json(200, reversal) });
    renderApp('/inventory/movements/13', [Roles.Purchasing]);

    expect(await screen.findByRole('heading', { name: 'Stock movement #13' })).toBeInTheDocument();
    expect(screen.getByText('Reversal of stock out')).toBeInTheDocument();
    expect(screen.getByText('+3 m²')).toBeInTheDocument();
    expect(screen.getByText(/^Mustafa Çelik \(E-0003\), /)).toBeInTheDocument();
    expect(screen.getByText('Issued twice')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: '#12' })).toHaveAttribute('href', '/inventory/movements/12');
    expect(screen.getByRole('link', { name: 'All movements of OAK-BOARD at WH-01' })).toHaveAttribute(
      'href',
      '/inventory/movements?itemId=50&locationId=1',
    );
  });
});

describe('taking back a count', () => {
  const surplus = {
    ...issue,
    movementId: 31,
    movementType: 'ADJUSTMENT_IN',
    movementTypeLabel: 'Count surplus',
    direction: 'IN',
    quantity: 2,
    reason: 'Weekly count',
    reversedByMovementId: null,
  };

  it("takes back a count's adjustment with a reason, and then links the reversal", async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'GET /api/stock/movements/{id}': [json(200, surplus), json(200, { ...surplus, reversedByMovementId: 32 })],
      'POST /api/stock/adjustments/{id}/reverse': () =>
        json(201, { ...reversal, movementId: 32, reversesMovementId: 31 }),
    });
    renderApp('/inventory/movements/31', [Roles.Purchasing]);

    await user.click(await screen.findByRole('button', { name: 'Take back' }));
    const dialog = screen.getByRole('dialog', { name: 'Take back movement #31?' });
    expect(dialog).toHaveTextContent('A reversal dated today takes the 2 m² this count found out of stock again.');
    await user.type(within(dialog).getByLabelText('Reason'), 'Counted the wrong shelf');
    await user.click(within(dialog).getByRole('button', { name: 'Take back' }));

    expect(await screen.findByRole('link', { name: '#32' })).toHaveAttribute('href', '/inventory/movements/32');
    expect(screen.queryByRole('button', { name: 'Take back' })).not.toBeInTheDocument();
    const [post] = server.to('POST', '/api/stock/adjustments/31/reverse');
    expect(post!.body).toEqual({ reason: 'Counted the wrong shelf' });
    expect(post!.headers.get('Idempotency-Key')).toBeTruthy();
  });

  it("shows the API's refusal", async () => {
    const user = userEvent.setup();
    fakeApi({
      'GET /api/stock/movements/{id}': () => json(200, surplus),
      'POST /api/stock/adjustments/{id}/reverse': () =>
        problem(409, 'insufficient_stock', 'There is not enough OAK-BOARD at WH-01.'),
    });
    renderApp('/inventory/movements/31', [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Take back' }));
    await user.type(screen.getByLabelText('Reason'), 'Counted the wrong shelf');
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Take back' }));

    expect(await screen.findByText('There is not enough OAK-BOARD at WH-01.')).toBeInTheDocument();
  });

  it("offers no take back for a document's movement", async () => {
    fakeApi({ 'GET /api/stock/movements/{id}': () => json(200, issue) });
    renderApp('/inventory/movements/12', [Roles.Production]);

    await screen.findByRole('heading', { name: 'Stock movement #12' });
    expect(screen.queryByRole('button', { name: 'Take back' })).not.toBeInTheDocument();
  });

  it('offers no take back for a count already taken back', async () => {
    fakeApi({ 'GET /api/stock/movements/{id}': () => json(200, { ...surplus, reversedByMovementId: 32 }) });
    renderApp('/inventory/movements/31', [Roles.Production]);

    await screen.findByRole('link', { name: '#32' });
    expect(screen.queryByRole('button', { name: 'Take back' })).not.toBeInTheDocument();
  });

  it('offers no take back to those who only read stock', async () => {
    fakeApi({ 'GET /api/stock/movements/{id}': () => json(200, surplus) });
    renderApp('/inventory/movements/31', [Roles.Sales]);

    await screen.findByRole('heading', { name: 'Stock movement #31' });
    expect(screen.queryByRole('button', { name: 'Take back' })).not.toBeInTheDocument();
  });
});

describe('the menu', () => {
  it('offers stock to Production, Purchasing and Admin', async () => {
    fakeApi({ 'GET /api/stock/balances': () => json(200, page([boards])), ...filters });
    renderApp('/inventory/stock', [Roles.Purchasing]);

    const menu = await screen.findByRole('navigation', { name: 'Menu' });
    expect(within(menu).getByRole('link', { name: 'Stock on hand' })).toBeInTheDocument();
    expect(within(menu).getByRole('link', { name: 'Stock movements' })).toBeInTheDocument();
    expect(within(menu).getByRole('link', { name: 'Count stock' })).toHaveAttribute('href', '/inventory/count');
    expect(within(menu).getByRole('link', { name: 'Transfers' })).toHaveAttribute('href', '/inventory/transfers');
    expect(within(menu).getByRole('link', { name: 'Below reorder level' })).toHaveAttribute(
      'href',
      '/inventory/below-reorder',
    );
  });
});
