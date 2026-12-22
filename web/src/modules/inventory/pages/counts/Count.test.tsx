import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page, problem } from '@/test/fake-api';
import { renderApp } from '@/test/render';

// The stock count screen, with the API's answers faked. The API's own checks (INV-5, CORE-6, CORE-7, CORE-11) have
// their tests in tests/Erp.IntegrationTests/Inventory.

const locations = page([
  { locationId: 1, locationCode: 'WH-01', locationName: 'Main warehouse', isActive: true },
  { locationId: 2, locationCode: 'WH-02', locationName: 'Old store', isActive: false },
]);
const items = page([
  { itemId: 50, itemCode: 'OAK-BOARD', itemName: 'Oak board', unitLabel: 'm²', isSerialized: false, isActive: true },
  { itemId: 60, itemCode: 'TBL-OAK', itemName: 'Oak table', unitLabel: 'pcs', isSerialized: true, isActive: true },
  { itemId: 70, itemCode: 'GLUE-OLD', itemName: 'Old glue', unitLabel: 'kg', isSerialized: false, isActive: false },
]);
const boards = { locationId: 1, locationCode: 'WH-01', itemId: 50, unitLabel: 'm²', quantity: 12.5 };
const lists = {
  'GET /api/stock-locations': () => json(200, locations),
  'GET /api/items': () => json(200, items),
};
const shortage = {
  movementId: 31,
  movementType: 'ADJUSTMENT_OUT',
  countedOn: '2026-12-20',
  recordedQuantity: 12.5,
  countedQuantity: 10,
  difference: -2.5,
};

describe('counting stock', () => {
  it('shows the stock on record and what the count will post, then what the API posted', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...lists,
      'GET /api/stock/balances': () => json(200, page([boards])),
      'POST /api/stock/adjustments': () => json(200, shortage),
    });
    renderApp('/inventory/count?locationId=1&itemId=50', [Roles.Production]);

    expect(await screen.findByText('On record: 12.5 m² of OAK-BOARD at WH-01.')).toBeInTheDocument();
    expect(screen.getByLabelText('Counted quantity')).toHaveAccessibleDescription('In m².');
    await user.type(screen.getByLabelText('Counted quantity'), '10');
    expect(
      screen.getByText('On record: 12.5 m² of OAK-BOARD at WH-01. Saving posts a shortage of 2.5 m².'),
    ).toBeInTheDocument();
    await user.type(screen.getByLabelText('Reason'), 'Weekly count');
    await user.click(screen.getByRole('button', { name: 'Record count' }));

    const last = await screen.findByRole('region', { name: 'Last count' });
    expect(within(last).getByText('−2.5 m²')).toBeInTheDocument();
    expect(within(last).getByRole('link', { name: '#31, Count shortage' })).toHaveAttribute(
      'href',
      '/inventory/movements/31',
    );
    const [post] = server.to('POST', '/api/stock/adjustments');
    expect(post!.body).toEqual({
      locationId: 1,
      itemId: 50,
      countedQuantity: 10,
      countedOn: null,
      reason: 'Weekly count',
    });
    expect(post!.headers.get('Idempotency-Key')).toBeTruthy();
    const balances = server.to('GET', '/api/stock/balances')[0]!.query;
    expect([balances.get('locationId'), balances.get('itemId'), balances.get('includeZero')]).toEqual([
      '1',
      '50',
      'true',
    ]);
    // Ready for the next item on the same shelf.
    expect(screen.getByLabelText('Location')).toHaveDisplayValue('WH-01 – Main warehouse');
    expect(screen.getByLabelText('Item')).toHaveDisplayValue('Choose an item');
    expect(screen.getByLabelText('Reason')).toHaveValue('Weekly count');
  });

  it('compares with the end of the count day, and says when the count matches', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...lists,
      'GET /api/stock/balances': (call) =>
        json(200, page(call.query.get('onDate') ? [{ ...boards, quantity: 8 }] : [boards])),
      'POST /api/stock/adjustments': () =>
        json(200, {
          ...shortage,
          movementId: null,
          movementType: null,
          recordedQuantity: 8,
          countedQuantity: 8,
          difference: 0,
        }),
    });
    renderApp('/inventory/count?locationId=1&itemId=50', [Roles.Purchasing]);

    await screen.findByText('On record: 12.5 m² of OAK-BOARD at WH-01.');
    await user.type(screen.getByLabelText(/Count day/), '2026-12-01');
    await user.type(screen.getByLabelText('Counted quantity'), '8');

    expect(
      await screen.findByText(
        'On record at the end of Dec 1, 2026: 8 m² of OAK-BOARD at WH-01. That matches: nothing will be posted.',
      ),
    ).toBeInTheDocument();
    expect(server.calls.some((call) => call.query.get('onDate') === '2026-12-01')).toBe(true);
    await user.type(screen.getByLabelText('Reason'), 'Year end');
    await user.click(screen.getByRole('button', { name: 'Record count' }));
    const last = await screen.findByRole('region', { name: 'Last count' });
    expect(within(last).getByText('Nothing: the count matched.')).toBeInTheDocument();
    expect(server.to('POST', '/api/stock/adjustments')[0]!.body).toMatchObject({ countedOn: '2026-12-01' });
  });

  it('leaves serial-numbered items and retired locations out, and says why for an item in the address', async () => {
    const user = userEvent.setup();
    fakeApi({ ...lists, 'GET /api/stock/balances': () => json(200, page([])) });
    renderApp('/inventory/count?locationId=1&itemId=60', [Roles.Production]);

    expect(
      await screen.findByText(
        "TBL-OAK has serial numbers, so it isn't counted here: its stock changes only through production receipts, transfers and shipments.",
      ),
    ).toBeInTheDocument();
    await user.click(screen.getByRole('link', { name: 'Count another item' }));

    const item = await screen.findByLabelText('Item');
    expect(within(item).queryByRole('option', { name: /TBL-OAK/ })).not.toBeInTheDocument();
    expect(within(item).getByRole('option', { name: 'GLUE-OLD – Old glue (retired)' })).toBeInTheDocument();
    expect(within(screen.getByLabelText('Location')).queryByRole('option', { name: /WH-02/ })).not.toBeInTheDocument();
  });

  it('checks the form before sending, and shows the API refusal', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...lists,
      'GET /api/stock/balances': () => json(200, page([boards])),
      'POST /api/stock/adjustments': () =>
        problem(409, 'stock_negative_on_date', 'Stock of OAK-BOARD at WH-01 would go below zero on 2 Dec 2026.'),
    });
    renderApp('/inventory/count', [Roles.Production]);

    await user.click(await screen.findByRole('button', { name: 'Record count' }));
    expect(screen.getByLabelText('Location')).toHaveAccessibleDescription('Fill this in.');
    expect(screen.getByLabelText('Item')).toHaveAccessibleDescription(/Fill this in\.$/);
    expect(screen.getByLabelText('Counted quantity')).toHaveAccessibleDescription('Fill this in.');
    expect(screen.getByLabelText('Reason')).toHaveAccessibleDescription(/Fill this in\.$/);

    await user.selectOptions(screen.getByLabelText('Location'), 'WH-01 – Main warehouse');
    await user.selectOptions(screen.getByLabelText('Item'), 'OAK-BOARD – Oak board');
    await user.type(screen.getByLabelText('Counted quantity'), '-1');
    await user.click(screen.getByRole('button', { name: 'Record count' }));
    expect(screen.getByLabelText('Counted quantity')).toHaveAccessibleDescription('In m². Enter 0 or more.');
    await user.clear(screen.getByLabelText('Counted quantity'));
    await user.type(screen.getByLabelText('Counted quantity'), '1.2345');
    await user.click(screen.getByRole('button', { name: 'Record count' }));
    expect(screen.getByLabelText('Counted quantity')).toHaveAccessibleDescription(
      'In m². Saved as 1.2345 Use at most 3 decimals.',
    );
    expect(server.writes()).toEqual([]);

    await user.clear(screen.getByLabelText('Counted quantity'));
    await user.type(screen.getByLabelText('Counted quantity'), '1');
    await user.type(screen.getByLabelText('Reason'), 'Spot check');
    await user.click(screen.getByRole('button', { name: 'Record count' }));
    expect(await screen.findByText(/would go below zero/)).toBeInTheDocument();
    expect(screen.queryByRole('region', { name: 'Last count' })).not.toBeInTheDocument();
  });

  it('sends those who read stock but do not write it to stock on hand', async () => {
    fakeApi({
      ...lists,
      'GET /api/stock/balances': () => json(200, page([])),
      'GET /api/item-categories': () => json(200, []),
    });
    const { router } = renderApp('/inventory/count', [Roles.Sales]);

    expect(await screen.findByRole('heading', { name: 'Stock on hand' })).toBeInTheDocument();
    await waitFor(() => expect(router.state.location.pathname).toBe('/inventory/stock'));
  });
});
