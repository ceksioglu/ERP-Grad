import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page, problem } from '@/test/fake-api';
import { renderApp } from '@/test/render';

// What the items screen does, with the API's answers faked. The API's rules have their own tests in
// tests/Erp.IntegrationTests.

const table = {
  itemId: 12,
  itemCode: 'MM-0001',
  itemName: 'Oak dining table',
  description: null,
  categoryCode: 'FINISHED_GOOD',
  categoryLabel: 'Finished good',
  unitCode: 'PIECE',
  unitLabel: 'Piece',
  isPurchasable: false,
  isManufacturable: true,
  isConsumable: false,
  isSellable: true,
  isSerialized: true,
  standardCost: 4200,
  listPrice: 8999.9,
  reorderLevel: 5,
  leadTimeDays: 14,
  isActive: true,
};
const oak = {
  ...table,
  itemId: 3,
  itemCode: 'HM-0001',
  itemName: 'Oak board',
  categoryCode: 'RAW_MATERIAL',
  categoryLabel: 'Raw material',
  unitCode: 'M3',
  unitLabel: 'Cubic metre',
  isPurchasable: true,
  isManufacturable: false,
  isConsumable: true,
  isSellable: false,
  isSerialized: false,
  listPrice: null,
};
const categories = [
  { categoryCode: 'RAW_MATERIAL', categoryLabel: 'Raw material' },
  { categoryCode: 'FINISHED_GOOD', categoryLabel: 'Finished good' },
];
const units = [
  { unitCode: 'PIECE', unitLabel: 'Piece', allowsFractions: false },
  { unitCode: 'M3', unitLabel: 'Cubic metre', allowsFractions: true },
];
const lookups = {
  'GET /api/item-categories': () => json(200, categories),
  'GET /api/units': () => json(200, units),
};
const list = '/master-data/items';

describe('the item list', () => {
  it('shows each item with its category, unit, uses and price', async () => {
    const server = fakeApi({ ...lookups, 'GET /api/items': () => json(200, page([table, oak])) });
    renderApp(list, [Roles.Admin]);

    const row = (await screen.findByRole('link', { name: 'MM-0001' })).closest('tr')!;
    expect(within(row).getByText('Oak dining table')).toBeInTheDocument();
    expect(within(row).getByText('Finished good')).toBeInTheDocument();
    expect(within(row).getByText('Piece')).toBeInTheDocument();
    expect(within(row).getByText('Made, Sold')).toBeInTheDocument();
    expect(within(row).getByText('₺8,999.90')).toBeInTheDocument();
    expect(within(row).getByText('Active')).toBeInTheDocument();
    const other = screen.getByRole('link', { name: 'HM-0001' }).closest('tr')!;
    expect(within(other).getByText('Bought, Used up')).toBeInTheDocument();
    expect(Object.fromEntries(server.to('GET', '/api/items')[0]!.query)).toEqual({
      includeInactive: 'false',
      page: '1',
      pageSize: '50',
    });
    expect(screen.getByRole('link', { name: 'New item' })).toBeInTheDocument();
  });

  it('searches a moment after typing, and keeps the search and filters in the address', async () => {
    const user = userEvent.setup();
    const server = fakeApi({ ...lookups, 'GET /api/items': () => json(200, page([oak])) });
    const { router } = renderApp(list, [Roles.Admin]);
    await screen.findByRole('link', { name: 'HM-0001' });

    await user.type(screen.getByLabelText('Code or name'), ' oak ');
    await waitFor(() => expect(router.state.location.search).toBe('?search=oak'));
    await user.selectOptions(screen.getByLabelText('Category'), 'Raw material');
    await user.click(screen.getByLabelText('Show retired items'));

    await waitFor(() =>
      expect(server.to('GET', '/api/items').at(-1)!.query.toString()).toBe(
        'search=oak&categoryCode=RAW_MATERIAL&includeInactive=true&page=1&pageSize=50',
      ),
    );
    // One search for the whole word, not one per letter.
    expect(server.to('GET', '/api/items').filter((call) => call.query.has('search'))).toHaveLength(3);
    expect(router.state.location.search).toBe('?search=oak&categoryCode=RAW_MATERIAL&includeInactive=true');
    expect(screen.getByLabelText('Code or name')).toHaveValue(' oak ');
  });

  it('opens with the search from the address, and shows the search the address goes back to', async () => {
    const server = fakeApi({ ...lookups, 'GET /api/items': () => json(200, page([oak])) });
    const { router } = renderApp(`${list}?search=board`, [Roles.Admin]);
    await screen.findByRole('link', { name: 'HM-0001' });

    expect(screen.getByLabelText('Code or name')).toHaveValue('board');
    expect(server.to('GET', '/api/items')[0]!.query.get('search')).toBe('board');

    await router.navigate(`${list}?search=table`);
    await waitFor(() => expect(screen.getByLabelText('Code or name')).toHaveValue('table'));
    await router.navigate(-1);
    await waitFor(() => expect(screen.getByLabelText('Code or name')).toHaveValue('board'));
  });

  it('shows the empty states', async () => {
    fakeApi({ ...lookups, 'GET /api/items': () => json(200, page([])) });
    renderApp(list, [Roles.Admin]);
    expect(await screen.findByText('No items yet.')).toBeInTheDocument();
  });

  it('says when nothing matches the search', async () => {
    fakeApi({ ...lookups, 'GET /api/items': () => json(200, page([])) });
    renderApp(`${list}?search=zzz`, [Roles.Admin]);
    expect(await screen.findByText('Nothing matches these filters.')).toBeInTheDocument();
  });
});

describe('a new item', () => {
  it('sends the values typed and opens the new item', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...lookups,
      'POST /api/items': () => json(201, table),
      'GET /api/items/{id}': () => json(200, table),
    });
    const { router } = renderApp(`${list}/new`, [Roles.Admin]);

    await user.type(await screen.findByLabelText('Code'), 'MM-0001');
    await user.type(screen.getByLabelText('Name'), ' Oak dining table ');
    await user.selectOptions(screen.getByLabelText('Category'), 'Finished good');
    await user.selectOptions(screen.getByLabelText('Unit'), 'Piece');
    await user.click(screen.getByLabelText('Made in production'));
    await user.click(screen.getByLabelText('Sold to customers'));
    await user.click(screen.getByLabelText('Each unit has its own serial number'));
    await user.type(screen.getByLabelText('List price (TRY)'), '8999.90');
    await user.type(screen.getByLabelText(/Lead time/), '14');
    await user.click(screen.getByRole('button', { name: 'Add item' }));

    await waitFor(() => expect(router.state.location.pathname).toBe(`${list}/12`));
    const [post] = server.writes();
    expect(post!.body).toEqual({
      itemCode: 'MM-0001',
      itemName: 'Oak dining table',
      description: null,
      categoryCode: 'FINISHED_GOOD',
      unitCode: 'PIECE',
      isPurchasable: false,
      isManufacturable: true,
      isConsumable: false,
      isSellable: true,
      isSerialized: true,
      standardCost: null,
      listPrice: 8999.9,
      reorderLevel: null,
      leadTimeDays: 14,
    });
    expect(post!.headers.get('Idempotency-Key')).toBeTruthy();
  });

  it('asks for at least one use and nothing else when the rest is empty', async () => {
    const user = userEvent.setup();
    const server = fakeApi(lookups);
    renderApp(`${list}/new`, [Roles.Admin]);

    await user.click(await screen.findByRole('button', { name: 'Add item' }));

    expect(screen.getByRole('group', { name: 'Used for' })).toHaveAccessibleDescription(
      'Tick at least one. Tick at least one: bought, made, used up in production or sold.',
    );
    expect(screen.getByLabelText('Code')).toHaveAccessibleDescription(/Fill this in\./);
    expect(screen.getByLabelText('Unit')).toHaveAccessibleDescription('Fill this in.');
    expect(screen.getByLabelText(/List price/)).not.toHaveAccessibleDescription(/Fill this in/);
    expect(server.writes()).toEqual([]);
  });

  it('asks for a list price when the item is sold, and checks the numbers', async () => {
    const user = userEvent.setup();
    const server = fakeApi(lookups);
    renderApp(`${list}/new`, [Roles.Admin]);

    await user.click(await screen.findByLabelText('Sold to customers'));
    expect(screen.getByText('List price (TRY)')).not.toHaveTextContent('optional');
    await user.type(screen.getByLabelText(/Standard cost/), '12.345');
    await user.type(screen.getByLabelText(/Reorder level/), '-1');
    await user.type(screen.getByLabelText(/Lead time/), '2.5');
    await user.click(screen.getByRole('button', { name: 'Add item' }));

    expect(screen.getByLabelText(/List price/)).toHaveAccessibleDescription(
      'Needed when the item is sold. An item that is sold needs a list price.',
    );
    expect(screen.getByLabelText(/Standard cost/)).toHaveAccessibleDescription(/Use at most 2 decimals\./);
    expect(screen.getByLabelText(/Reorder level/)).toHaveAccessibleDescription(/Enter 0 or more\./);
    expect(screen.getByLabelText(/Lead time/)).toHaveAccessibleDescription('Enter a whole number of days.');
    expect(screen.getByRole('group', { name: 'Used for' })).toHaveAccessibleDescription('Tick at least one.');
    expect(server.writes()).toEqual([]);
  });

  it('says a serial-numbered item is made, not bought', async () => {
    const user = userEvent.setup();
    const server = fakeApi(lookups);
    renderApp(`${list}/new`, [Roles.Admin]);

    await user.click(await screen.findByLabelText('Bought from suppliers'));
    await user.click(screen.getByLabelText('Each unit has its own serial number'));
    await user.click(screen.getByRole('button', { name: 'Add item' }));

    expect(screen.getByRole('group', { name: 'Tracking' })).toHaveAccessibleDescription(
      'A serial-numbered item is made, not bought: untick Bought from suppliers or this.',
    );
    expect(screen.getByRole('group', { name: 'Used for' })).toHaveAccessibleDescription('Tick at least one.');
    expect(server.writes()).toEqual([]);
  });

  it("shows the API's refusal, and its messages next to their fields", async () => {
    const user = userEvent.setup();
    fakeApi({
      ...lookups,
      'POST /api/items': [
        problem(409, 'item_code_taken', 'Item code MM-0001 is already taken.'),
        problem(400, 'invalid_request', 'Some values are invalid.', { leadTimeDays: ['At most 3650 days.'] }),
      ],
    });
    renderApp(`${list}/new`, [Roles.Admin]);

    await user.type(await screen.findByLabelText('Code'), 'MM-0001');
    await user.type(screen.getByLabelText('Name'), 'Oak dining table');
    await user.selectOptions(screen.getByLabelText('Category'), 'Finished good');
    await user.selectOptions(screen.getByLabelText('Unit'), 'Piece');
    await user.click(screen.getByLabelText('Made in production'));
    await user.type(screen.getByLabelText(/Lead time/), '9999');
    await user.click(screen.getByRole('button', { name: 'Add item' }));
    expect(await screen.findByText('Item code MM-0001 is already taken.')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Add item' }));
    expect(await screen.findByText('Some values are invalid.')).toBeInTheDocument();
    expect(screen.getByLabelText(/Lead time/)).toHaveAccessibleDescription('At most 3650 days.');
  });
});

describe('one item', () => {
  it("saves changes with PUT, and shows why a used item's unit can't change", async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...lookups,
      'GET /api/items/{id}': () => json(200, oak),
      'PUT /api/items/{id}': [
        problem(
          409,
          'item_unit_in_use',
          "The unit of HM-0001 can't change: it already has stock, orders or other records in M3.",
        ),
        json(200, { ...oak, itemName: 'Oak board, planed' }),
      ],
    });
    renderApp(`${list}/3`, [Roles.Admin]);

    expect(await screen.findByLabelText('Unit')).toHaveAccessibleDescription(
      "It can't change once the item has stock, orders or any other record.",
    );
    expect(screen.getByRole('group', { name: 'Tracking' })).toHaveAccessibleDescription(
      "It can't change once the item has stock, orders or any other record.",
    );
    expect(screen.getByLabelText(/Reorder level/)).toHaveValue('5');
    await screen.findByRole('option', { name: 'Piece' });
    expect(screen.getByLabelText('Unit')).toHaveDisplayValue('Cubic metre');
    await user.selectOptions(screen.getByLabelText('Unit'), 'Piece');
    await user.click(screen.getByRole('button', { name: 'Save' }));
    expect(await screen.findByText(/The unit of HM-0001 can't change/)).toBeInTheDocument();

    await user.selectOptions(screen.getByLabelText('Unit'), 'Cubic metre');
    const name = screen.getByLabelText('Name');
    await user.clear(name);
    await user.type(name, 'Oak board, planed');
    await user.click(screen.getByRole('button', { name: 'Save' }));

    expect(await screen.findByText('Saved.')).toBeInTheDocument();
    expect(server.to('PUT', '/api/items/3')[1]!.body).toMatchObject({
      itemName: 'Oak board, planed',
      unitCode: 'M3',
      isPurchasable: true,
      isConsumable: true,
      standardCost: 4200,
      reorderLevel: 5,
      leadTimeDays: 14,
    });
  });

  it('asks before retiring it, then retires it with a key', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...lookups,
      'GET /api/items/{id}': [json(200, table), json(200, { ...table, isActive: false })],
      'POST /api/items/{id}/deactivate': () => json(200, { ...table, isActive: false }),
    });
    renderApp(`${list}/12`, [Roles.Admin]);

    await user.click(await screen.findByRole('button', { name: 'Retire' }));
    await user.click(
      within(screen.getByRole('dialog', { name: 'Retire MM-0001?' })).getByRole('button', { name: 'Retire' }),
    );

    expect(await screen.findByRole('button', { name: 'Bring back into use' })).toBeInTheDocument();
    const [post] = server.writes();
    expect(post!.path).toBe('/api/items/12/deactivate');
    expect(post!.headers.get('Idempotency-Key')).toBeTruthy();
  });
});

describe('for Production, who can read but not change items', () => {
  it('shows the list without "New item"', async () => {
    fakeApi({ ...lookups, 'GET /api/items': () => json(200, page([table])) });
    renderApp(list, [Roles.Production]);

    expect(await screen.findByRole('link', { name: 'MM-0001' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'New item' })).not.toBeInTheDocument();
  });

  it('shows an item with no form and no Retire', async () => {
    fakeApi({ ...lookups, 'GET /api/items/{id}': () => json(200, table) });
    renderApp(`${list}/12`, [Roles.Production]);

    expect(await screen.findByText('₺8,999.90')).toBeInTheDocument();
    expect(screen.getByText('Made in production, Sold to customers')).toBeInTheDocument();
    expect(screen.getByText('5 Piece')).toBeInTheDocument();
    expect(screen.getByText('14 days')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Retire' })).not.toBeInTheDocument();
    expect(screen.queryByLabelText('Name')).not.toBeInTheDocument();
  });

  it('is sent back to the list from the new item page', async () => {
    fakeApi({ ...lookups, 'GET /api/items': () => json(200, page([table])) });
    const { router } = renderApp(`${list}/new`, [Roles.Production]);

    await waitFor(() => expect(router.state.location.pathname).toBe(list));
  });

  it('does not see Master data in the menu, while Admin does', async () => {
    fakeApi({});
    renderApp('/', [Roles.Production]);
    await screen.findByRole('heading', { name: 'Welcome, Test User 7' });
    expect(screen.queryByRole('link', { name: 'Items' })).not.toBeInTheDocument();
  });
});

describe('for Admin', () => {
  it('lists Items under Master data', async () => {
    fakeApi({});
    renderApp('/', [Roles.Admin]);

    const menu = await screen.findByRole('navigation', { name: 'Menu' });
    expect(within(menu).getByRole('link', { name: 'Items' })).toHaveAttribute('href', list);
    expect(within(menu).getByText('Master data')).toBeInTheDocument();
  });
});
