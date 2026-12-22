import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page, problem } from '@/test/fake-api';
import { renderApp } from '@/test/render';

// What the stock location screen does, with the API's answers faked.

const main = {
  locationId: 1,
  locationCode: 'DEPO-ANA',
  locationName: 'Ana Depo',
  locationType: 'WAREHOUSE',
  locationTypeLabel: 'Warehouse',
  isActive: true,
};
const store = {
  ...main,
  locationId: 3,
  locationCode: 'STORE-IST-01',
  locationName: 'Karaköy',
  locationType: 'STORE',
  locationTypeLabel: 'Store',
};
const list = '/master-data/locations';

describe('the stock location list', () => {
  it('shows each location with its type', async () => {
    fakeApi({ 'GET /api/stock-locations': () => json(200, page([main, store])) });
    renderApp(list, [Roles.Admin]);

    const row = (await screen.findByRole('link', { name: 'STORE-IST-01' })).closest('tr')!;
    expect(within(row).getByText('Karaköy')).toBeInTheDocument();
    expect(within(row).getByText('Store')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'New location' })).toBeInTheDocument();
  });

  it('is in the Master data menu for Admin, after the other four', async () => {
    fakeApi({});
    renderApp('/', [Roles.Admin]);

    const menu = await screen.findByRole('navigation', { name: 'Menu' });
    const links = within(menu)
      .getAllByRole('link')
      .map((link) => link.getAttribute('href'))
      .filter((href) => href?.startsWith('/master-data/'));
    expect(links).toEqual([
      '/master-data/items',
      '/master-data/customers',
      '/master-data/suppliers',
      '/master-data/departments',
      '/master-data/locations',
    ]);
  });
});

describe('a new stock location', () => {
  it('asks for every field, then sends them', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'POST /api/stock-locations': () => json(201, { ...store, locationId: 6 }),
      'GET /api/stock-locations/{id}': () => json(200, { ...store, locationId: 6 }),
    });
    const { router } = renderApp(`${list}/new`, [Roles.Admin]);

    await user.click(await screen.findByRole('button', { name: 'Add location' }));
    expect(screen.getByLabelText('Type')).toHaveAccessibleDescription('Fill this in.');
    expect(server.writes()).toEqual([]);

    await user.type(screen.getByLabelText('Code'), 'STORE-IST-02');
    await user.type(screen.getByLabelText('Name'), 'Kadıköy');
    await user.selectOptions(screen.getByLabelText('Type'), 'Store');
    await user.click(screen.getByRole('button', { name: 'Add location' }));

    await waitFor(() => expect(router.state.location.pathname).toBe(`${list}/6`));
    expect(server.writes()[0]!.body).toEqual({
      locationCode: 'STORE-IST-02',
      locationName: 'Kadıköy',
      locationType: 'STORE',
    });
  });
});

describe('one stock location', () => {
  it("shows why a location holding stock can't be retired", async () => {
    const user = userEvent.setup();
    fakeApi({
      'GET /api/stock-locations/{id}': () => json(200, main),
      'POST /api/stock-locations/{id}/deactivate': () =>
        problem(409, 'location_has_stock', 'Stock location DEPO-ANA still holds stock. Move it or count it out first.'),
    });
    renderApp(`${list}/1`, [Roles.Admin]);

    await user.click(await screen.findByRole('button', { name: 'Retire' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Retire' }));

    expect(await screen.findByText(/DEPO-ANA still holds stock/)).toBeInTheDocument();
  });

  it('is read-only for Production', async () => {
    fakeApi({ 'GET /api/stock-locations/{id}': () => json(200, main) });
    renderApp(`${list}/1`, [Roles.Production]);

    expect(await screen.findByText('Warehouse')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Retire' })).not.toBeInTheDocument();
    expect(screen.queryByLabelText('Code')).not.toBeInTheDocument();
  });
});
