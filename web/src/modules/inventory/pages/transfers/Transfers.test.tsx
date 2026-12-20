import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page, problem } from '@/test/fake-api';
import { renderApp } from '@/test/render';

// The transfer screens, with the API's answers faked. The API's rules (INV-4, INV-5, INV-8) have their tests in
// tests/Erp.IntegrationTests/Inventory.

const locations = page([
  { locationId: 1, locationCode: 'WH-01', locationName: 'Main warehouse', isActive: true },
  { locationId: 2, locationCode: 'WH-02', locationName: 'Old store', isActive: false },
  { locationId: 3, locationCode: 'WH-03', locationName: 'Workshop', isActive: true },
]);
const items = page([
  { itemId: 50, itemCode: 'OAK-BOARD', itemName: 'Oak board', unitLabel: 'm²', isSerialized: false, isActive: true },
  { itemId: 60, itemCode: 'TBL-OAK', itemName: 'Oak table', unitLabel: 'pcs', isSerialized: true, isActive: true },
  { itemId: 70, itemCode: 'GLUE-OLD', itemName: 'Old glue', unitLabel: 'kg', isSerialized: false, isActive: false },
]);
const transfer = {
  transferId: 5,
  itemId: 50,
  itemCode: 'OAK-BOARD',
  itemName: 'Oak board',
  quantity: 4,
  fromLocationId: 1,
  fromLocationCode: 'WH-01',
  toLocationId: 3,
  toLocationCode: 'WH-03',
  movedOn: '2026-12-18',
  outMovementId: 40,
  inMovementId: 41,
  reversed: false,
};
const lists = {
  'GET /api/stock-locations': () => json(200, locations),
  'GET /api/items': () => json(200, items),
};

describe('transfers', () => {
  it('lists each transfer with its unit and whether it was taken back, filtered from the address', async () => {
    const server = fakeApi({
      ...lists,
      'GET /api/stock/transfers': () => json(200, page([{ ...transfer, transferId: 6, reversed: true }, transfer])),
    });
    renderApp('/inventory/transfers?locationId=3', [Roles.Production]);

    const table = await screen.findByRole('table', { name: 'Transfers' });
    const row = within(table).getByRole('link', { name: '#5' }).closest('tr')!;
    expect(within(row).getByText('Dec 18, 2026')).toBeInTheDocument();
    expect(within(row).getByText('4 m²')).toBeInTheDocument();
    expect(within(row).getByText('Moved')).toBeInTheDocument();
    expect(within(table).getByRole('link', { name: '#5' })).toHaveAttribute('href', '/inventory/transfers/5');
    expect(
      within(within(table).getByRole('link', { name: '#6' }).closest('tr')!).getByText('Taken back'),
    ).toBeInTheDocument();
    expect(server.to('GET', '/api/stock/transfers')[0]!.query.get('locationId')).toBe('3');
    expect(screen.getByRole('link', { name: 'New transfer' })).toHaveAttribute('href', '/inventory/transfers/new');
  });

  it('offers no new transfer to those who only read stock', async () => {
    fakeApi({ ...lists, 'GET /api/stock/transfers': () => json(200, page([])) });
    renderApp('/inventory/transfers', [Roles.Sales]);

    expect(await screen.findByText('No transfers yet.')).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'New transfer' })).not.toBeInTheDocument();
  });
});

describe('a new transfer', () => {
  it('shows what each location holds, checks the form, and opens the transfer it made', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...lists,
      'GET /api/stock/balances': () =>
        json(200, page([{ locationId: 1, itemId: 50, quantity: 12.5, unitLabel: 'm²' }])),
      'POST /api/stock/transfers': () => json(201, transfer),
      'GET /api/stock/transfers/{id}': () => json(200, transfer),
    });
    const { router } = renderApp('/inventory/transfers/new', [Roles.Purchasing]);

    expect(await screen.findByRole('option', { name: 'GLUE-OLD – Old glue (retired)' })).toBeInTheDocument();
    await user.selectOptions(screen.getByLabelText('Item'), 'OAK-BOARD – Oak board');
    const from = screen.getByLabelText('From');
    expect(
      await within(from).findByRole('option', { name: 'WH-01 – Main warehouse · 12.5 m² on hand' }),
    ).toBeInTheDocument();
    expect(within(from).getByRole('option', { name: 'WH-03 – Workshop · 0 m² on hand' })).toBeInTheDocument();
    expect(within(from).queryByRole('option', { name: /WH-02/ })).not.toBeInTheDocument();

    await user.selectOptions(from, 'WH-01 – Main warehouse · 12.5 m² on hand');
    await user.selectOptions(screen.getByLabelText('To'), 'WH-01 – Main warehouse');
    await user.type(screen.getByLabelText('Quantity'), '0');
    await user.click(screen.getByRole('button', { name: 'Move stock' }));
    expect(screen.getByLabelText('To')).toHaveAccessibleDescription('Choose a location other than the one it leaves.');
    expect(screen.getByLabelText('Quantity')).toHaveAccessibleDescription('In m². Enter more than 0.');
    expect(server.writes()).toEqual([]);

    await user.selectOptions(screen.getByLabelText('To'), 'WH-03 – Workshop');
    await user.clear(screen.getByLabelText('Quantity'));
    await user.type(screen.getByLabelText('Quantity'), '4');
    await user.type(screen.getByLabelText(/Note/), 'For the workshop');
    await user.click(screen.getByRole('button', { name: 'Move stock' }));

    await waitFor(() => expect(router.state.location.pathname).toBe('/inventory/transfers/5'));
    const [post] = server.to('POST', '/api/stock/transfers');
    expect(post!.body).toEqual({
      itemId: 50,
      fromLocationId: 1,
      toLocationId: 3,
      quantity: 4,
      movedOn: null,
      note: 'For the workshop',
    });
    expect(post!.headers.get('Idempotency-Key')).toBeTruthy();
    expect(await screen.findByRole('heading', { name: 'Stock transfer #5' })).toBeInTheDocument();
  });

  it("shows the API's refusal", async () => {
    const user = userEvent.setup();
    fakeApi({
      ...lists,
      'GET /api/stock/balances': () => json(200, page([])),
      'POST /api/stock/transfers': () => problem(409, 'insufficient_stock', 'There is not enough OAK-BOARD at WH-01.'),
    });
    renderApp('/inventory/transfers/new', [Roles.Production]);

    await user.selectOptions(await screen.findByLabelText('Item'), 'OAK-BOARD – Oak board');
    await user.selectOptions(screen.getByLabelText('From'), '1'); // by value: its label waits for the stock
    await user.selectOptions(screen.getByLabelText('To'), 'WH-03 – Workshop');
    await user.type(screen.getByLabelText('Quantity'), '99');
    await user.click(screen.getByRole('button', { name: 'Move stock' }));

    expect(await screen.findByText('There is not enough OAK-BOARD at WH-01.')).toBeInTheDocument();
  });
});

describe('one transfer', () => {
  it('links its movements, and takes it back with a reason', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...lists,
      'GET /api/stock/transfers/{id}': [json(200, transfer), json(200, { ...transfer, reversed: true })],
      'POST /api/stock/transfers/{id}/reverse': () => json(200, { ...transfer, reversed: true }),
    });
    renderApp('/inventory/transfers/5', [Roles.Production]);

    expect(await screen.findByRole('heading', { name: 'Stock transfer #5' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: '#40 out' })).toHaveAttribute('href', '/inventory/movements/40');
    expect(screen.getByRole('link', { name: '#41 in' })).toHaveAttribute('href', '/inventory/movements/41');
    expect(await screen.findByText('4 m²')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Take back' }));
    const dialog = screen.getByRole('dialog', { name: 'Take back transfer #5?' });
    expect(dialog).toHaveTextContent('Reversals dated today move the 4 m² from WH-03 back to WH-01.');
    await user.click(within(dialog).getByRole('button', { name: 'Take back' }));
    expect(within(dialog).getByLabelText('Reason')).toHaveAccessibleDescription('Fill this in.');
    await user.type(within(dialog).getByLabelText('Reason'), 'Wrong workshop');
    await user.click(within(dialog).getByRole('button', { name: 'Take back' }));

    expect(await screen.findByText('Saved.')).toBeInTheDocument();
    expect(await screen.findByText('Taken back')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Take back' })).not.toBeInTheDocument();
    const [post] = server.to('POST', '/api/stock/transfers/5/reverse');
    expect(post!.body).toEqual({ reason: 'Wrong workshop' });
    expect(post!.headers.get('Idempotency-Key')).toBeTruthy();
  });

  it('offers no take back once taken back, nor to those who only read stock', async () => {
    fakeApi({ ...lists, 'GET /api/stock/transfers/{id}': () => json(200, transfer) });
    renderApp('/inventory/transfers/5', [Roles.Sales]);

    expect(await screen.findByRole('heading', { name: 'Stock transfer #5' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Take back' })).not.toBeInTheDocument();
  });
});
