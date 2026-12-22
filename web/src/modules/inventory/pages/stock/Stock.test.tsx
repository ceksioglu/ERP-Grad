import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page } from '@/test/fake-api';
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
  { itemId: 60, itemCode: 'TBL-OAK', itemName: 'Oak table', unitCode: 'PIECE', unitLabel: 'pcs', isActive: true },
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

describe('the menu', () => {
  it('offers stock to Production, Purchasing and Admin', async () => {
    fakeApi({ 'GET /api/stock/balances': () => json(200, page([boards])), ...filters });
    renderApp('/inventory/stock', [Roles.Purchasing]);

    expect(await screen.findByRole('link', { name: 'Stock on hand' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Stock movements' })).toBeInTheDocument();
  });
});
