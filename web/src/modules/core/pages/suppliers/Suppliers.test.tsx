import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page, problem } from '@/test/fake-api';
import { renderApp } from '@/test/render';

// What the supplier screen does, with the API's answers faked.

const forest = {
  supplierId: 1,
  supplierCode: 'T-0001',
  supplierName: 'Kuzey Orman Ürünleri San. ve Tic. A.Ş.',
  taxOffice: 'Bolu',
  taxNumber: '5678901233',
  contactPerson: 'Hakan Öz',
  email: null,
  phone: '0374 222 33 44',
  address: null,
  city: 'Bolu',
  paymentTermsDays: 45,
  isActive: true,
};
const list = '/master-data/suppliers';

describe('the supplier list', () => {
  it('shows each supplier with its payment terms, and Purchasing can add one', async () => {
    fakeApi({ 'GET /api/suppliers': () => json(200, page([forest])) });
    renderApp(list, [Roles.Purchasing]);

    const row = (await screen.findByRole('link', { name: 'T-0001' })).closest('tr')!;
    expect(within(row).getByText('Kuzey Orman Ürünleri San. ve Tic. A.Ş.')).toBeInTheDocument();
    expect(within(row).getByText('5678901233')).toBeInTheDocument();
    expect(within(row).getByText('45')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'New supplier' })).toBeInTheDocument();
    const menu = screen.getByRole('navigation', { name: 'Menu' });
    expect(within(menu).getByRole('link', { name: 'Suppliers' })).toBeInTheDocument();
    expect(within(menu).queryByRole('link', { name: 'Customers' })).not.toBeInTheDocument();
    expect(within(menu).queryByRole('link', { name: 'Items' })).not.toBeInTheDocument();
  });
});

describe('a new supplier', () => {
  it('checks the VKN and the payment terms, then sends the values', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'POST /api/suppliers': () => json(201, { ...forest, supplierId: 7 }),
      'GET /api/suppliers/{id}': () => json(200, { ...forest, supplierId: 7 }),
    });
    const { router } = renderApp(`${list}/new`, [Roles.Purchasing]);

    await user.type(await screen.findByLabelText('Name'), 'Kuzey Orman');
    const taxNumber = screen.getByLabelText(/Tax number/);
    await user.type(taxNumber, '5678901234');
    await user.type(screen.getByLabelText(/Payment terms/), '30.5');
    await user.click(screen.getByRole('button', { name: 'Add supplier' }));

    expect(taxNumber).toHaveAccessibleDescription(/The check digits don't match/);
    expect(screen.getByLabelText(/Payment terms/)).toHaveAccessibleDescription('Enter a whole number of days.');
    expect(server.writes()).toEqual([]);

    await user.clear(taxNumber);
    await user.type(taxNumber, '5678901233');
    await user.clear(screen.getByLabelText(/Payment terms/));
    await user.type(screen.getByLabelText(/Payment terms/), '45');
    await user.click(screen.getByRole('button', { name: 'Add supplier' }));

    await waitFor(() => expect(router.state.location.pathname).toBe(`${list}/7`));
    expect(server.writes()[0]!.body).toEqual({
      supplierName: 'Kuzey Orman',
      taxOffice: null,
      taxNumber: '5678901233',
      contactPerson: null,
      email: null,
      phone: null,
      address: null,
      city: null,
      paymentTermsDays: 45,
    });
  });

  it('shows the email message from the API next to its field', async () => {
    const user = userEvent.setup();
    fakeApi({
      'POST /api/suppliers': () =>
        problem(400, 'invalid_request', 'Some values are invalid.', { email: ['Enter a valid email address.'] }),
    });
    renderApp(`${list}/new`, [Roles.Purchasing]);

    await user.type(await screen.findByLabelText('Name'), 'Kuzey Orman');
    await user.type(screen.getByLabelText(/Email/), 'nobody');
    await user.click(screen.getByRole('button', { name: 'Add supplier' }));

    expect(await screen.findByText('Some values are invalid.')).toBeInTheDocument();
    expect(screen.getByLabelText(/Email/)).toHaveAccessibleDescription('Enter a valid email address.');
  });
});

describe('for Sales, who can read but not change suppliers', () => {
  it('shows a supplier with its payment terms, no form and no Retire', async () => {
    fakeApi({ 'GET /api/suppliers/{id}': () => json(200, forest) });
    renderApp(`${list}/1`, [Roles.Sales]);

    expect(await screen.findByText('45 days')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Retire' })).not.toBeInTheDocument();
    expect(screen.queryByLabelText('Name')).not.toBeInTheDocument();
  });

  it('is sent back to the list from the new supplier page', async () => {
    fakeApi({ 'GET /api/suppliers': () => json(200, page([forest])) });
    const { router } = renderApp(`${list}/new`, [Roles.Sales]);

    await waitFor(() => expect(router.state.location.pathname).toBe(list));
    expect(screen.queryByRole('link', { name: 'New supplier' })).not.toBeInTheDocument();
  });
});
