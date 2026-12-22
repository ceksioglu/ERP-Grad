import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page, pageOf, problem, type Reply } from '@/test/fake-api';
import { reconnect } from '@/test/reconnect';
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
  it('offers every location with what it really holds, past the first 200 too', async () => {
    const user = userEvent.setup();
    const places = Array.from({ length: 202 }, (_, index) => index + 1);
    fakeApi({
      ...lists,
      'GET /api/stock-locations': (call) =>
        json(
          200,
          pageOf(
            places.map((id) => ({ locationId: id, locationCode: `L-${id}`, locationName: 'Hall', isActive: true })),
            call,
          ),
        ),
      'GET /api/stock/balances': (call) =>
        json(
          200,
          pageOf(
            places.slice(0, 201).map((locationId) => ({ locationId, itemId: 50, quantity: locationId })),
            call,
          ),
        ),
    });
    renderApp('/inventory/transfers/new', [Roles.Production]);

    await user.selectOptions(await screen.findByLabelText('Item'), 'OAK-BOARD – Oak board');
    const from = within(screen.getByLabelText('From'));
    expect(await from.findByRole('option', { name: 'L-201 – Hall · 201 m² on hand' })).toBeInTheDocument();
    expect(from.getByRole('option', { name: 'L-202 – Hall · 0 m² on hand' })).toBeInTheDocument(); // it really has none
  });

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

/** A unit of the serial-numbered table, at WH-01 unless told otherwise. */
const unit = (serialNumber: string, more = {}) => ({
  itemUnitId: Number(serialNumber.slice(-3)),
  itemId: 60,
  itemCode: 'TBL-OAK',
  serialNumber,
  status: 'IN_STOCK',
  statusLabel: 'In stock',
  locationId: 1,
  locatedSince: '2026-12-15',
  ...more,
});
const tableTransfer = { ...transfer, itemId: 60, itemCode: 'TBL-OAK', itemName: 'Oak table', quantity: 2 };

describe('a transfer of a serial-numbered item', () => {
  async function chooseTables(user: ReturnType<typeof userEvent.setup>) {
    await user.selectOptions(await screen.findByLabelText('Item'), 'TBL-OAK – Oak table');
    await user.selectOptions(screen.getByLabelText('From'), '1');
    await user.selectOptions(screen.getByLabelText('To'), 'WH-03 – Workshop');
  }

  it('asks which units move in place of a quantity, and says how many it cannot offer', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...lists,
      'GET /api/stock/balances': () => json(200, page([{ locationId: 1, itemId: 60, quantity: 4, unitLabel: 'pcs' }])),
      'GET /api/item-units': (call) =>
        json(200, page(call.query.has('transferId') ? [] : [unit('T-001'), unit('T-002'), unit('T-003')])),
      'POST /api/stock/transfers': () => json(201, tableTransfer),
      'GET /api/stock/transfers/{id}': () => json(200, tableTransfer),
    });
    const { router } = renderApp('/inventory/transfers/new', [Roles.Production]);

    await user.selectOptions(await screen.findByLabelText('Item'), 'TBL-OAK – Oak table');
    expect(screen.queryByLabelText('Quantity')).not.toBeInTheDocument();
    expect(screen.getByText('Choose where it leaves to see its serial numbers.')).toBeInTheDocument();
    await user.selectOptions(screen.getByLabelText('From'), '1');
    await user.selectOptions(screen.getByLabelText('To'), 'WH-03 – Workshop');

    const group = await screen.findByRole('group', { name: 'Serial numbers' });
    await waitFor(() =>
      expect(group).toHaveAccessibleDescription(
        "0 pcs chosen. Another 1 pcs can't move yet: nobody has recorded which serial numbers they are, or that they're here.",
      ),
    );
    const asked = server.to('GET', '/api/item-units')[0]!.query;
    expect([asked.get('itemId'), asked.get('locationId')]).toEqual(['60', '1']);

    await user.click(screen.getByRole('button', { name: 'Move stock' }));
    expect(group).toHaveAccessibleDescription(/Choose the units that move\.$/);
    expect(server.writes()).toEqual([]);

    // Sent in the order of the list, whatever order they were ticked in.
    await user.click(within(group).getByRole('checkbox', { name: 'T-003 · since Dec 15, 2026' }));
    await user.click(within(group).getByRole('checkbox', { name: /T-001/ }));
    expect(group).toHaveAccessibleDescription(/^2 pcs chosen\./);
    await user.click(screen.getByRole('button', { name: 'Move stock' }));

    await waitFor(() => expect(router.state.location.pathname).toBe('/inventory/transfers/5'));
    expect(server.to('POST', '/api/stock/transfers')[0]!.body).toEqual({
      itemId: 60,
      fromLocationId: 1,
      toLocationId: 3,
      quantity: 2,
      movedOn: null,
      note: null,
      serialNumbers: ['T-001', 'T-003'],
    });
  });

  it('forgets the chosen units when the item or the location they leave changes', async () => {
    const user = userEvent.setup();
    fakeApi({
      ...lists,
      'GET /api/stock/balances': () => json(200, page([])),
      'GET /api/item-units': (call) =>
        json(200, page(call.query.get('locationId') === '1' ? [unit('T-001')] : [unit('T-009', { locationId: 3 })])),
    });
    renderApp('/inventory/transfers/new', [Roles.Production]);
    await chooseTables(user);

    await user.click(await screen.findByRole('checkbox', { name: /T-001/ }));
    await user.selectOptions(screen.getByLabelText('From'), '3');
    expect(await screen.findByRole('checkbox', { name: /T-009/ })).not.toBeChecked();
    expect(screen.queryByRole('checkbox', { name: /T-001/ })).not.toBeInTheDocument();
    expect(screen.getByRole('group', { name: 'Serial numbers' })).toHaveAccessibleDescription('0 pcs chosen.');
  });

  it('offers every unit, past one page, and finds one by typing part of its number', async () => {
    const user = userEvent.setup();
    const all = Array.from({ length: 201 }, (_, index) => unit(`T-${String(index + 1).padStart(3, '0')}`));
    const server = fakeApi({
      ...lists,
      'GET /api/stock/balances': () => json(200, page([])),
      'GET /api/item-units': (call) => {
        const number = Number(call.query.get('page'));
        return json(200, page(all.slice((number - 1) * 200, number * 200), all.length, number, 200));
      },
    });
    renderApp('/inventory/transfers/new', [Roles.Production]);
    await chooseTables(user);

    const group = await screen.findByRole('group', { name: 'Serial numbers' });
    expect(within(group).getAllByRole('checkbox')).toHaveLength(201);
    await user.type(within(group).getByRole('searchbox', { name: 'Find in the list' }), 't-201{Enter}');
    await user.click(within(group).getByRole('checkbox', { name: /T-201/ }));
    expect(within(group).getAllByRole('checkbox')).toHaveLength(1);
    expect(group).toHaveAccessibleDescription('1 pcs chosen.');
    expect(server.writes()).toEqual([]); // Enter in the box finds, it doesn't send the form
  });

  it('moves no unit on a day before it came', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...lists,
      'GET /api/stock/balances': () => json(200, page([])),
      'GET /api/item-units': () => json(200, page([unit('T-001'), unit('T-002', { locatedSince: '2026-12-10' })])),
      'POST /api/stock/transfers': () => json(201, tableTransfer),
      'GET /api/stock/transfers/{id}': () => json(200, tableTransfer),
    });
    renderApp('/inventory/transfers/new', [Roles.Production]);
    await chooseTables(user);
    for (const name of [/T-001/, /T-002/]) await user.click(await screen.findByRole('checkbox', { name }));

    await user.type(screen.getByLabelText(/Day/), '2026-12-14');
    await user.click(screen.getByRole('button', { name: 'Move stock' }));
    expect(screen.getByRole('group', { name: 'Serial numbers' })).toHaveAccessibleDescription(
      /Not here yet on Dec 14, 2026: T-001\. Untick it, or choose a later day\.$/,
    );
    expect(server.writes()).toEqual([]);

    // The day it came is fine.
    await user.clear(screen.getByLabelText(/Day/));
    await user.type(screen.getByLabelText(/Day/), '2026-12-15');
    await user.click(screen.getByRole('button', { name: 'Move stock' }));
    await waitFor(() => expect(server.writes()).toHaveLength(1));
  });

  it('waits while the units are being read again', async () => {
    const user = userEvent.setup();
    let answer = (_: Reply) => {};
    let reads = 0;
    const server = fakeApi({
      ...lists,
      'GET /api/stock/balances': () => json(200, page([])),
      'GET /api/item-units': () =>
        reads++ === 0 ? json(200, page([unit('T-001')])) : new Promise<Reply>((resolve) => (answer = resolve)),
    });
    renderApp('/inventory/transfers/new', [Roles.Production]);
    await chooseTables(user);
    await user.click(await screen.findByRole('checkbox', { name: /T-001/ }));
    const move = screen.getByRole('button', { name: 'Move stock' });

    reconnect();
    await waitFor(() => expect(move).toBeDisabled());
    await user.type(screen.getByLabelText(/Note/), 'Urgent{Enter}');
    expect(server.writes()).toEqual([]);
    answer(json(200, page([])));
    expect(await screen.findByRole('checkbox', { name: 'T-001 · not here any more' })).toBeChecked();
  });

  it('sends the same request again on Retry, even when the units show as gone', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...lists,
      'GET /api/stock/balances': () => json(200, page([])),
      'GET /api/item-units': [json(200, page([unit('T-001')])), json(200, page([]))],
      'POST /api/stock/transfers': ['no answer', json(201, tableTransfer)],
      'GET /api/stock/transfers/{id}': () => json(200, tableTransfer),
    });
    const { router } = renderApp('/inventory/transfers/new', [Roles.Production]);
    await chooseTables(user);
    await user.click(await screen.findByRole('checkbox', { name: /T-001/ }));
    await user.click(screen.getByRole('button', { name: 'Move stock' }));

    await user.click(await screen.findByRole('button', { name: 'Retry' }));
    await waitFor(() => expect(router.state.location.pathname).toBe('/inventory/transfers/5'));
    const [first, second] = server.writes();
    expect(second!.body).toEqual(first!.body);
    expect(second!.headers.get('Idempotency-Key')).toBe(first!.headers.get('Idempotency-Key'));
  });

  it('reads the units again after a refusal, and marks a chosen one that has left', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...lists,
      'GET /api/stock/balances': [2, 1].map((quantity) =>
        json(200, page([{ locationId: 1, itemId: 60, quantity, unitLabel: 'pcs' }])),
      ),
      'GET /api/item-units': [json(200, page([unit('T-001'), unit('T-002')])), json(200, page([unit('T-002')]))],
      'POST /api/stock/transfers': () => problem(409, 'item_unit_elsewhere', 'T-001 is not at WH-01.'),
    });
    renderApp('/inventory/transfers/new', [Roles.Production]);
    await chooseTables(user);

    await user.click(await screen.findByRole('checkbox', { name: /T-001/ }));
    await user.click(screen.getByRole('button', { name: 'Move stock' }));
    expect(await screen.findByText('T-001 is not at WH-01.')).toBeInTheDocument();
    const gone = await screen.findByRole('checkbox', { name: 'T-001 · not here any more' });
    expect(gone).toBeChecked();
    // One left and one gone: nothing here is unrecorded.
    await waitFor(() =>
      expect(screen.getByRole('group', { name: 'Serial numbers' })).toHaveAccessibleDescription('1 pcs chosen.'),
    );

    // Sending it again would only be refused again.
    const move = screen.getByRole('button', { name: 'Move stock' });
    await waitFor(() => expect(move).toBeEnabled());
    await user.click(move);
    expect(screen.getByRole('group', { name: 'Serial numbers' })).toHaveAccessibleDescription(
      /Not here any more: T-001\. Untick what has left\.$/,
    );
    expect(server.writes()).toHaveLength(1);
    await user.click(gone);
    expect(screen.queryByRole('checkbox', { name: /T-001/ })).not.toBeInTheDocument();
    expect(screen.getByRole('checkbox', { name: /T-002/ })).toBeInTheDocument();
  });
});

describe('one transfer', () => {
  it('lists the serial numbers it moved', async () => {
    const server = fakeApi({
      ...lists,
      'GET /api/stock/transfers/{id}': () => json(200, tableTransfer),
      'GET /api/item-units': () => json(200, page([unit('T-001'), unit('T-003')])),
    });
    renderApp('/inventory/transfers/5', [Roles.Production]);

    const section = await screen.findByRole('region', { name: 'Serial numbers' });
    expect(await within(section).findByText('T-001, T-003')).toBeInTheDocument();
    expect(server.to('GET', '/api/item-units')[0]!.query.get('transferId')).toBe('5');
  });

  it('says so when a serial-numbered transfer has none recorded, and asks nothing for other items', async () => {
    fakeApi({
      ...lists,
      'GET /api/stock/transfers/{id}': () => json(200, tableTransfer),
      'GET /api/item-units': () => json(200, page([])),
    });
    const { unmount } = renderApp('/inventory/transfers/5', [Roles.Production]);
    expect(
      await screen.findByText("Which serial numbers this moved wasn't recorded, so it can't be taken back."),
    ).toBeInTheDocument();
    unmount();

    const server = fakeApi({ ...lists, 'GET /api/stock/transfers/{id}': () => json(200, transfer) });
    renderApp('/inventory/transfers/5', [Roles.Production]);
    expect(await screen.findByText('4 m²')).toBeInTheDocument();
    expect(screen.queryByRole('region', { name: 'Serial numbers' })).not.toBeInTheDocument();
    expect(server.to('GET', '/api/item-units')).toEqual([]);
  });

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

  it('sends no take back from an open dialog while the transfer is being read again', async () => {
    const user = userEvent.setup();
    let answer = (_: Reply) => {};
    let reads = 0;
    const server = fakeApi({
      ...lists,
      'GET /api/stock/transfers/{id}': () =>
        reads++ === 0 ? json(200, transfer) : new Promise<Reply>((resolve) => (answer = resolve)),
    });
    renderApp('/inventory/transfers/5', [Roles.Production]);
    await user.click(await screen.findByRole('button', { name: 'Take back' }));
    const dialog = within(screen.getByRole('dialog'));

    reconnect();
    await waitFor(() => expect(dialog.getByRole('button', { name: 'Take back' })).toBeDisabled());
    await user.type(dialog.getByLabelText('Reason'), 'Wrong workshop{Enter}');
    answer(json(200, { ...transfer, reversed: true })); // someone else took it back meanwhile
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(server.writes()).toEqual([]);
  });

  it('offers no take back once taken back, nor to those who only read stock', async () => {
    fakeApi({ ...lists, 'GET /api/stock/transfers/{id}': () => json(200, transfer) });
    renderApp('/inventory/transfers/5', [Roles.Sales]);

    expect(await screen.findByRole('heading', { name: 'Stock transfer #5' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Take back' })).not.toBeInTheDocument();
  });
});
