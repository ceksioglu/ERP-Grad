import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page, problem } from '@/test/fake-api';
import { renderApp } from '@/test/render';

// What the customer screen does, with the API's answers faked. The API's rules have their own tests in
// tests/Erp.IntegrationTests.

const hotel = {
  customerId: 1,
  customerCode: 'M-0001',
  customerName: 'Güneş Otel İşletmeleri A.Ş.',
  customerType: 'CORPORATE',
  customerTypeLabel: 'Corporate',
  taxOffice: 'Antalya Kurumlar',
  taxNumber: '1234567890',
  contactPerson: 'Murat Aydın',
  email: 'satinalma@gunesotel.example',
  phone: '0242 111 22 33',
  address: 'Lara Cad. No: 10',
  city: 'Antalya',
  createdOn: '2026-11-02',
  isActive: true,
};
const person = {
  ...hotel,
  customerId: 4,
  customerCode: 'M-0004',
  customerName: 'Ali Veli Kara',
  customerType: 'INDIVIDUAL',
  customerTypeLabel: 'Individual',
  taxNumber: '12345678950',
  city: 'İzmir',
};
const list = '/master-data/customers';

describe('the customer list', () => {
  it('shows each customer, and Sales can add one', async () => {
    const server = fakeApi({ 'GET /api/customers': () => json(200, page([hotel, person])) });
    renderApp(list, [Roles.Sales]);

    const row = (await screen.findByRole('link', { name: 'M-0001' })).closest('tr')!;
    expect(within(row).getByText('Güneş Otel İşletmeleri A.Ş.')).toBeInTheDocument();
    expect(within(row).getByText('Corporate')).toBeInTheDocument();
    expect(within(row).getByText('1234567890')).toBeInTheDocument();
    expect(within(row).getByText('Antalya')).toBeInTheDocument();
    expect(within(row).getByText('Active')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'New customer' })).toBeInTheDocument();
    expect(Object.fromEntries(server.to('GET', '/api/customers')[0]!.query)).toEqual({
      includeInactive: 'false',
      page: '1',
      pageSize: '50',
    });
  });

  it('searches by number or name and keeps it in the address', async () => {
    const user = userEvent.setup();
    const server = fakeApi({ 'GET /api/customers': () => json(200, page([person])) });
    const { router } = renderApp(list, [Roles.Sales]);
    await screen.findByRole('link', { name: 'M-0004' });

    await user.type(screen.getByLabelText('Number or name'), 'kara');
    await user.click(screen.getByLabelText('Show retired customers'));

    await waitFor(() =>
      expect(Object.fromEntries(new URLSearchParams(router.state.location.search))).toEqual({
        search: 'kara',
        includeInactive: 'true',
      }),
    );
    await waitFor(() =>
      expect(Object.fromEntries(server.to('GET', '/api/customers').at(-1)!.query)).toEqual({
        search: 'kara',
        includeInactive: 'true',
        page: '1',
        pageSize: '50',
      }),
    );
  });
});

describe('a new customer', () => {
  it('sends the values typed, empty ones as null, and opens the new customer', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'POST /api/customers': () => json(201, { ...person, customerId: 9 }),
      'GET /api/customers/{id}': () => json(200, { ...person, customerId: 9 }),
    });
    const { router } = renderApp(`${list}/new`, [Roles.Sales]);

    expect(await screen.findByText('It gets the next customer number, such as M-0012.')).toBeInTheDocument();
    await user.type(screen.getByLabelText('Name'), ' Ali Veli Kara ');
    await user.selectOptions(screen.getByLabelText('Type'), 'Individual');
    await user.type(screen.getByLabelText(/Tax number/), ' 12345678950 ');
    await user.type(screen.getByLabelText(/City/), 'İzmir');
    await user.click(screen.getByRole('button', { name: 'Add customer' }));

    await waitFor(() => expect(router.state.location.pathname).toBe(`${list}/9`));
    expect(server.writes()[0]!.body).toEqual({
      customerName: 'Ali Veli Kara',
      customerType: 'INDIVIDUAL',
      taxOffice: null,
      taxNumber: '12345678950',
      contactPerson: null,
      email: null,
      phone: null,
      address: null,
      city: 'İzmir',
    });
  });

  it('checks the tax number for the type, as the API does, and sends nothing', async () => {
    const user = userEvent.setup();
    const server = fakeApi({});
    renderApp(`${list}/new`, [Roles.Sales]);

    const taxNumber = await screen.findByLabelText(/Tax number/);
    expect(taxNumber).toHaveAccessibleDescription(
      "A company's VKN (10 digits) or a person's TC kimlik no (11 digits).",
    );
    await user.click(screen.getByRole('button', { name: 'Add customer' }));
    expect(screen.getByLabelText('Name')).toHaveAccessibleDescription('Fill this in.');
    expect(screen.getByLabelText('Type')).toHaveAccessibleDescription('Fill this in.');

    await user.type(screen.getByLabelText('Name'), 'Ali Veli Kara');
    await user.selectOptions(screen.getByLabelText('Type'), 'Individual');
    await user.type(taxNumber, '1234567890');
    await user.click(screen.getByRole('button', { name: 'Add customer' }));
    expect(taxNumber).toHaveAccessibleDescription(
      "A person's TC kimlik no: 11 digits. A TC kimlik no has 11 digits and doesn't start with 0.",
    );

    await user.clear(taxNumber);
    await user.type(taxNumber, '12345678901');
    await user.click(screen.getByRole('button', { name: 'Add customer' }));
    expect(taxNumber).toHaveAccessibleDescription(/The check digits don't match/);

    await user.selectOptions(screen.getByLabelText('Type'), 'Corporate');
    await user.click(screen.getByRole('button', { name: 'Add customer' }));
    expect(taxNumber).toHaveAccessibleDescription("A company's VKN: 10 digits. A VKN has 10 digits.");
    expect(server.writes()).toEqual([]);
  });

  it("shows the API's refusal", async () => {
    const user = userEvent.setup();
    fakeApi({
      'POST /api/customers': () =>
        problem(409, 'customer_tax_number_taken', 'Another customer already has this tax number.'),
    });
    renderApp(`${list}/new`, [Roles.Sales]);

    await user.type(await screen.findByLabelText('Name'), 'Güneş Otel');
    await user.selectOptions(screen.getByLabelText('Type'), 'Corporate');
    await user.type(screen.getByLabelText(/Tax number/), '1234567890');
    await user.click(screen.getByRole('button', { name: 'Add customer' }));

    expect(await screen.findByText('Another customer already has this tax number.')).toBeInTheDocument();
  });
});

describe('one customer', () => {
  it("doesn't check an old tax number again while it stays as it was, like the API", async () => {
    const user = userEvent.setup();
    const old = { ...hotel, taxNumber: '1111111111' }; // saved before the check existed
    const server = fakeApi({
      'GET /api/customers/{id}': () => json(200, old),
      'PUT /api/customers/{id}': () => json(200, { ...old, phone: '0242 999 00 00' }),
    });
    renderApp(`${list}/1`, [Roles.Sales]);

    expect(await screen.findByText('Added on Nov 2, 2026')).toBeInTheDocument();
    const phone = screen.getByLabelText(/Phone/);
    await user.clear(phone);
    await user.type(phone, '0242 999 00 00');
    await user.click(screen.getByRole('button', { name: 'Save' }));

    expect(await screen.findByText('Saved.')).toBeInTheDocument();
    expect(server.writes()[0]!.body).toMatchObject({ taxNumber: '1111111111', phone: '0242 999 00 00' });

    await user.selectOptions(screen.getByLabelText('Type'), 'Individual');
    await user.click(screen.getByRole('button', { name: 'Save' }));
    expect(screen.getByLabelText(/Tax number/)).toHaveAccessibleDescription(/A TC kimlik no has 11 digits/);
    expect(server.writes()).toHaveLength(1);
  });

  it('asks before retiring it, then retires it', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'GET /api/customers/{id}': [json(200, hotel), json(200, { ...hotel, isActive: false })],
      'POST /api/customers/{id}/deactivate': () => json(200, { ...hotel, isActive: false }),
    });
    renderApp(`${list}/1`, [Roles.Sales]);

    await user.click(await screen.findByRole('button', { name: 'Retire' }));
    await user.click(
      within(screen.getByRole('dialog', { name: 'Retire M-0001?' })).getByRole('button', { name: 'Retire' }),
    );

    expect(await screen.findByRole('button', { name: 'Bring back into use' })).toBeInTheDocument();
    expect(server.writes()[0]!.path).toBe('/api/customers/1/deactivate');
  });
});

describe('for Production, who can read but not change customers', () => {
  it('shows a customer with no form and no Retire, and no menu entry', async () => {
    fakeApi({ 'GET /api/customers/{id}': () => json(200, hotel) });
    renderApp(`${list}/1`, [Roles.Production]);

    expect(await screen.findByText('Murat Aydın')).toBeInTheDocument();
    expect(screen.getByText('1234567890')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Retire' })).not.toBeInTheDocument();
    expect(screen.queryByLabelText('Name')).not.toBeInTheDocument();
    const menu = screen.getByRole('navigation', { name: 'Menu' });
    expect(within(menu).queryByRole('link', { name: 'Customers' })).not.toBeInTheDocument();
  });
});
