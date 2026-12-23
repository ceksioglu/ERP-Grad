import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page, problem, type Reply } from '@/test/fake-api';
import { reconnect } from '@/test/reconnect';
import { renderApp } from '@/test/render';
import { today } from './values';

// The customer order screens, with the API's answers faked. The API's rules (SAL-1 to SAL-5, CORE-3) have their own
// tests in tests/Erp.IntegrationTests/Sales.

const customer = {
  customerId: 3,
  customerCode: 'M-0003',
  customerName: 'Deniz Mobilya',
  customerType: 'CORPORATE',
  customerTypeLabel: 'Company',
  createdOn: '2026-01-05',
  isActive: true,
};
const retiredCustomer = {
  ...customer,
  customerId: 4,
  customerCode: 'M-0004',
  customerName: 'Eski Evim',
  isActive: false,
};
const chair = {
  itemId: 20,
  itemCode: 'MM-0002',
  itemName: 'Chair',
  categoryCode: 'FINISHED_GOOD',
  categoryLabel: 'Finished goods',
  unitCode: 'PIECE',
  unitLabel: 'pcs',
  isPurchasable: false,
  isManufacturable: true,
  isConsumable: false,
  isSellable: true,
  isSerialized: false,
  listPrice: 2250.5,
  isActive: true,
};
const varnish = { ...chair, itemId: 21, itemCode: 'SM-0002', itemName: 'Varnish', isSellable: false, listPrice: null };
const oldStool = { ...chair, itemId: 22, itemCode: 'MM-0009', itemName: 'Stool', isActive: false };
const line = {
  orderLineId: 71,
  orderId: 12,
  lineNo: 1,
  itemId: 20,
  quantity: 40,
  unitPrice: 2250.5,
  taxRate: 20,
  progress: {
    orderedQuantity: 40,
    shippedQuantity: 0,
    remainingToShipQuantity: 40,
    availableToInvoiceQuantity: 0,
    canShip: false,
    canInvoice: false,
    isSerialized: false,
    shipmentDate: '2026-12-22',
    invoiceAsOfDate: '2026-12-22',
  },
};
const draft = {
  orderId: 12,
  orderNo: 'SO-2026-0012',
  customerId: 3,
  orderedOn: '2026-12-21',
  currencyCode: 'TRY',
  status: 'DRAFT',
  statusLabel: 'Draft',
  lines: [line],
};
const confirmed = {
  ...draft,
  status: 'CONFIRMED',
  statusLabel: 'Confirmed',
  lines: [
    {
      ...line,
      progress: { ...line.progress, shippedQuantity: 25, remainingToShipQuantity: 15, availableToInvoiceQuantity: 10 },
    },
  ],
};
const list = '/sales/orders';
const one = '/sales/orders/12';

const names = {
  'GET /api/customers': () => json(200, page([customer, retiredCustomer])),
  'GET /api/items': () => json(200, page([chair, varnish, oldStool])),
};

describe('the list', () => {
  it('shows each order with its customer, day and status', async () => {
    fakeApi({ ...names, 'GET /api/sales-orders': () => json(200, page([confirmed])) });
    renderApp(list, [Roles.Sales]);

    const row = await screen.findByRole('row', { name: /SO-2026-0012/ });
    expect(await within(row).findByText('Deniz Mobilya')).toBeInTheDocument();
    expect(within(row).getByText('Dec 21, 2026')).toBeInTheDocument();
    expect(within(row).getByText('Confirmed')).toBeInTheDocument();
    expect(within(row).getByRole('link', { name: 'SO-2026-0012' })).toHaveAttribute('href', one);
    expect(screen.getByRole('link', { name: 'New order' })).toBeInTheDocument();
  });

  it('reads a customer alone when the customer list does not have it', async () => {
    const api = fakeApi({
      ...names,
      'GET /api/sales-orders': () => json(200, page([{ ...confirmed, customerId: 950 }])),
      'GET /api/customers/{id}': () => json(200, { ...customer, customerId: 950, customerName: 'Uzak Ltd.' }),
    });
    renderApp(list, [Roles.Sales]);

    expect(await screen.findByText('Uzak Ltd.')).toBeInTheDocument();
    expect(api.to('GET', '/api/customers/950')).toHaveLength(1);
  });

  it('asks the API for the page in the address', async () => {
    const api = fakeApi({ ...names, 'GET /api/sales-orders': () => json(200, page([confirmed], 120, 2)) });
    renderApp(`${list}?page=2`, [Roles.Sales]);

    await screen.findByText('SO-2026-0012');
    expect(api.to('GET', '/api/sales-orders')[0]!.query.get('page')).toBe('2');
  });

  it('says when there are none, and offers a new one only to who can write', async () => {
    fakeApi({ ...names, 'GET /api/sales-orders': () => json(200, page([])) });
    renderApp(list, [Roles.Production]);

    expect(await screen.findByText('No customer orders yet.')).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'New order' })).not.toBeInTheDocument();
  });

  it('shows an error with a way to try again', async () => {
    fakeApi({ ...names, 'GET /api/sales-orders': () => problem(403, 'forbidden', "You can't open this.") });
    renderApp(list, [Roles.Sales]);

    expect(await screen.findByText("You can't open this.")).toBeInTheDocument();
  });
});

describe('a new order', () => {
  const routes = {
    ...names,
    'GET /api/sales-orders': () =>
      json(
        200,
        page(
          ['SO-2026-0009', 'SO-2026-0011', 'SO-2026-0010'].map((orderNo, at) => ({
            ...draft,
            orderId: 9 - at,
            orderNo,
          })),
        ),
      ),
    'GET /api/sales-orders/{id}': () => json(200, { ...draft, lines: [] }),
  };

  it('is sent with today and lira unless changed, and opens', async () => {
    const api = fakeApi({ ...routes, 'POST /api/sales-orders': () => json(201, draft) });
    const { router } = renderApp(`${list}/new`, [Roles.Sales]);
    const user = userEvent.setup();

    expect(await screen.findByText('Must be new. Recent orders go up to SO-2026-0011.')).toBeInTheDocument();
    await user.type(screen.getByLabelText('Order number'), ' SO-2026-0012 ');
    await user.selectOptions(await screen.findByLabelText('Customer'), 'M-0003 – Deniz Mobilya');
    await user.click(screen.getByRole('button', { name: 'Create order' }));

    await waitFor(() => expect(router.state.location.pathname).toBe(one));
    expect(api.writes()[0]!.body).toEqual({
      orderNo: 'SO-2026-0012',
      customerId: 3,
      orderedOn: today(),
      currencyCode: 'TRY',
    });
  });

  it('offers only active customers', async () => {
    fakeApi(routes);
    renderApp(`${list}/new`, [Roles.Sales]);

    expect(await screen.findByRole('option', { name: 'M-0003 – Deniz Mobilya' })).toBeInTheDocument();
    expect(screen.queryByRole('option', { name: /Eski Evim/ })).not.toBeInTheDocument();
  });

  it('asks for what is missing without sending anything', async () => {
    const api = fakeApi(routes);
    renderApp(`${list}/new`, [Roles.Sales]);

    await userEvent.click(await screen.findByRole('button', { name: 'Create order' }));
    expect(screen.getAllByText('Fill this in.')).toHaveLength(2); // the number and the customer
    expect(api.writes()).toHaveLength(0);
  });

  it.each([
    ['sales_order_no_taken', 'That sales order number is already in use.'],
    ['already_exists', 'A record with these values already exists.'],
  ])('says at the number when it is already used (%s)', async (code, title) => {
    fakeApi({ ...routes, 'POST /api/sales-orders': () => problem(409, code, title) });
    renderApp(`${list}/new`, [Roles.Sales]);
    const user = userEvent.setup();

    await user.type(await screen.findByLabelText('Order number'), 'SO-2026-0011');
    await user.selectOptions(
      await screen.findByLabelText('Customer'),
      await screen.findByRole('option', { name: /M-0003/ }),
    );
    await user.click(screen.getByRole('button', { name: 'Create order' }));

    await waitFor(() =>
      expect(screen.getByLabelText('Order number')).toHaveAccessibleDescription(
        /Another order already has this number\./,
      ),
    );
    expect(screen.getByLabelText('Order number')).toHaveValue('SO-2026-0011');
  });

  it('is only for who can write', async () => {
    fakeApi(routes);
    const { router } = renderApp(`${list}/new`, [Roles.HR]);
    await waitFor(() => expect(router.state.location.pathname).toBe(list));
  });
});

describe('a draft order', () => {
  const routes = { ...names, 'GET /api/sales-orders/{id}': () => json(200, draft) };

  it('adds a line with the list price and the standard tax rate filled in', async () => {
    const api = fakeApi({ ...routes, 'POST /api/sales-orders/{id}/lines': () => json(201, line) });
    renderApp(one, [Roles.Sales]);
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Add line' }));
    const dialog = screen.getByRole('dialog', { name: 'Add a line' });
    await user.selectOptions(within(dialog).getByLabelText('Item'), 'MM-0002 – Chair');
    expect(within(dialog).getByLabelText('Unit price')).toHaveValue('2250.5');
    expect(within(dialog).getByLabelText('Tax rate')).toHaveValue('20');
    await user.type(within(dialog).getByLabelText('Quantity'), '15');
    await user.click(within(dialog).getByRole('button', { name: 'Add line' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(api.to('POST', '/api/sales-orders/12/lines')[0]!.body).toEqual({
      itemId: 20,
      quantity: 15,
      unitPrice: 2250.5,
      taxRate: 20,
    });
    expect(api.to('GET', one.replace('/sales/orders', '/api/sales-orders')).length).toBeGreaterThan(1);
  });

  it('offers only active items that are for sale', async () => {
    fakeApi(routes);
    renderApp(one, [Roles.Sales]);

    await screen.findByText('MM-0002 – Chair');
    await userEvent.click(screen.getByRole('button', { name: 'Add line' }));
    const options = within(screen.getByLabelText('Item')).getAllByRole('option');
    expect(options.map((option) => option.textContent)).toEqual(['Choose an item…', 'MM-0002 – Chair']);
  });

  it('fills in no price when the order is in another currency', async () => {
    fakeApi({ ...names, 'GET /api/sales-orders/{id}': () => json(200, { ...draft, currencyCode: 'EUR' }) });
    renderApp(one, [Roles.Sales]);

    await screen.findByText('MM-0002 – Chair');
    await userEvent.click(screen.getByRole('button', { name: 'Add line' }));
    await userEvent.selectOptions(screen.getByLabelText('Item'), 'MM-0002 – Chair');
    expect(screen.getByLabelText('Unit price')).toHaveValue('');
    expect(screen.getByText('For one, in EUR, without tax.')).toBeInTheDocument();
  });

  it('keeps a refused line open with the reason', async () => {
    fakeApi({
      ...routes,
      'POST /api/sales-orders/{id}/lines': () => problem(400, 'whole_quantity_required', 'Pieces are whole numbers.'),
    });
    renderApp(one, [Roles.Sales]);
    const user = userEvent.setup();

    await screen.findByText('MM-0002 – Chair');
    await user.click(screen.getByRole('button', { name: 'Add line' }));
    await user.selectOptions(screen.getByLabelText('Item'), 'MM-0002 – Chair');
    await user.type(screen.getByLabelText('Quantity'), '1.5');
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Add line' }));

    expect(await within(screen.getByRole('dialog')).findByText('Pieces are whole numbers.')).toBeInTheDocument();
    expect(screen.getByLabelText('Quantity')).toHaveValue('1.5');
  });

  it('changes a line with its own values', async () => {
    const api = fakeApi({ ...routes, 'PUT /api/sales-orders/{id}/lines/{lineId}': () => json(200, line) });
    renderApp(one, [Roles.Sales]);
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Change' }));
    const dialog = screen.getByRole('dialog', { name: 'Change line 1' });
    const quantity = within(dialog).getByLabelText('Quantity');
    expect(quantity).toHaveValue('40');
    await user.clear(quantity);
    await user.type(quantity, '50');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(api.to('PUT', '/api/sales-orders/12/lines/71')[0]!.body).toEqual({
      itemId: 20,
      quantity: 50,
      unitPrice: 2250.5,
      taxRate: 20,
    });
  });

  it('removes a line after asking', async () => {
    const api = fakeApi({ ...routes, 'DELETE /api/sales-orders/{id}/lines/{lineId}': () => json(200, line) });
    renderApp(one, [Roles.Sales]);
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Remove' }));
    expect(api.writes()).toHaveLength(0);
    await user.click(
      within(screen.getByRole('dialog', { name: 'Remove line 1?' })).getByRole('button', { name: 'Remove' }),
    );
    await waitFor(() => expect(api.to('DELETE', '/api/sales-orders/12/lines/71')).toHaveLength(1));
  });

  it('is confirmed after asking, and its lines can no longer be changed', async () => {
    const api = fakeApi({
      ...names,
      'GET /api/sales-orders/{id}': [json(200, draft), json(200, confirmed)],
      'POST /api/sales-orders/{id}/confirmation': () => json(200, confirmed),
    });
    renderApp(one, [Roles.Sales]);
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Confirm order' }));
    const dialog = screen.getByRole('dialog', { name: 'Confirm SO-2026-0012?' });
    expect(api.writes()).toHaveLength(0);
    await user.click(within(dialog).getByRole('button', { name: 'Confirm order' }));

    expect(await screen.findByText('Confirmed')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Add line' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Confirm order' })).not.toBeInTheDocument();
  });

  describe("can't be confirmed while a line change", () => {
    const confirmButton = () => screen.getByRole('button', { name: 'Confirm order' });

    /** Removes line 1, or changes it, up to sending the request. */
    async function send(change: 'remove' | 'save') {
      const user = userEvent.setup();
      await user.click(await screen.findByRole('button', { name: change === 'remove' ? 'Remove' : 'Change' }));
      expect(confirmButton()).toBeEnabled();
      const dialog = within(screen.getByRole('dialog'));
      await user.click(dialog.getByRole('button', { name: change === 'remove' ? 'Remove' : 'Save' }));
      return user;
    }

    it.each(['remove', 'save'] as const)('is on its way or its lines are not reloaded yet (%s)', async (change) => {
      let answer = (_: Response) => {};
      let reload = (_: Response) => {};
      const write = () => new Promise<Response>((resolve) => (answer = resolve));
      let reads = 0;
      fakeApi({
        ...names,
        'GET /api/sales-orders/{id}': () =>
          reads++ === 0 ? json(200, draft) : new Promise<Response>((resolve) => (reload = resolve)),
        'DELETE /api/sales-orders/{id}/lines/{lineId}': write,
        'PUT /api/sales-orders/{id}/lines/{lineId}': write,
      });
      renderApp(one, [Roles.Sales]);
      await send(change);

      expect(await screen.findByText('Saving…')).toBeInTheDocument();
      expect(confirmButton()).toBeDisabled();
      answer(json(200, line));
      await waitFor(() => expect(reads).toBe(2)); // saved, and reading the order again
      expect(confirmButton()).toBeDisabled();
      reload(json(200, draft));
      await waitFor(() => expect(confirmButton()).toBeEnabled());
    });

    it.each(['remove', 'save'] as const)('got no clear answer, until Retry settles it (%s)', async (change) => {
      const answers: Reply[] = ['no answer', json(200, line)];
      const api = fakeApi({
        ...routes,
        'DELETE /api/sales-orders/{id}/lines/{lineId}': answers,
        'PUT /api/sales-orders/{id}/lines/{lineId}': answers,
      });
      renderApp(one, [Roles.Sales]);
      const user = await send(change);

      const retry = await screen.findByRole('button', { name: 'Retry' });
      expect(confirmButton()).toBeDisabled();
      await user.click(retry);
      await waitFor(() => expect(confirmButton()).toBeEnabled());
      expect(api.writes()).toHaveLength(2);
    });

    it('was saved but the order could not be read again: the page shows only the error until it can', async () => {
      fakeApi({
        ...names,
        'GET /api/sales-orders/{id}': [json(200, draft), problem(403, 'forbidden', 'Not now.'), json(200, draft)],
        'DELETE /api/sales-orders/{id}/lines/{lineId}': () => json(200, line),
      });
      renderApp(one, [Roles.Sales]);
      const user = await send('remove');

      expect(await screen.findByText('Not now.')).toBeInTheDocument();
      expect(screen.queryByRole('button', { name: 'Confirm order' })).not.toBeInTheDocument();
      await user.click(screen.getByRole('button', { name: 'Retry' }));
      await waitFor(() => expect(confirmButton()).toBeEnabled());
    });
  });

  describe('sends nothing from an open dialog while the order is being read again', () => {
    /** The first read answers at once; the next one waits for `reload`. */
    function heldReload() {
      let reload = (_: Response) => {};
      let reads = 0;
      const api = fakeApi({
        ...names,
        'GET /api/sales-orders/{id}': () =>
          reads++ === 0 ? json(200, draft) : new Promise<Response>((resolve) => (reload = resolve)),
        'POST /api/sales-orders/{id}/confirmation': () => json(200, confirmed),
      });
      return { api, reload: (answer: Response) => reload(answer) };
    }

    it('confirming it', async () => {
      const { api, reload } = heldReload();
      renderApp(one, [Roles.Sales]);
      const user = userEvent.setup();
      await user.click(await screen.findByRole('button', { name: 'Confirm order' }));
      const yes = within(screen.getByRole('dialog')).getByRole('button', { name: 'Confirm order' });

      reconnect();
      await waitFor(() => expect(yes).toBeDisabled());
      await user.click(yes);
      expect(api.writes()).toEqual([]);
      reload(json(200, confirmed)); // someone else confirmed it meanwhile
      await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
      expect(api.writes()).toEqual([]);
    });

    it('removing a line', async () => {
      const { api, reload } = heldReload();
      renderApp(one, [Roles.Sales]);
      const user = userEvent.setup();
      await user.click(await screen.findByRole('button', { name: 'Remove' }));
      const yes = within(screen.getByRole('dialog')).getByRole('button', { name: 'Remove' });

      reconnect();
      await waitFor(() => expect(yes).toBeDisabled());
      reload(json(200, draft));
      await waitFor(() => expect(yes).toBeEnabled());
      expect(api.writes()).toEqual([]);
    });

    it('changing a line, with the button or with Enter; what was typed stays', async () => {
      const { api, reload } = heldReload();
      renderApp(one, [Roles.Sales]);
      const user = userEvent.setup();
      await user.click(await screen.findByRole('button', { name: 'Change' }));
      const dialog = within(screen.getByRole('dialog'));
      const quantity = dialog.getByLabelText('Quantity');

      reconnect();
      await waitFor(() => expect(dialog.getByRole('button', { name: 'Save' })).toBeDisabled());
      await user.clear(quantity);
      await user.type(quantity, '35{Enter}');
      expect(api.writes()).toEqual([]);
      reload(json(200, draft));
      await waitFor(() => expect(dialog.getByRole('button', { name: 'Save' })).toBeEnabled());
      expect(quantity).toHaveValue('35');
    });

    it('nor starts a line change right after it was confirmed', async () => {
      const { reload } = heldReload();
      renderApp(one, [Roles.Sales]);
      const user = userEvent.setup();
      await user.click(await screen.findByRole('button', { name: 'Confirm order' }));
      await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Confirm order' }));

      expect(await screen.findByText('Saved.')).toBeInTheDocument();
      for (const name of ['Add line', 'Change', 'Remove', 'Confirm order'])
        expect(screen.getByRole('button', { name })).toBeDisabled();
      reload(json(200, confirmed));
      await waitFor(() => expect(screen.queryByRole('button', { name: 'Add line' })).not.toBeInTheDocument());
    });
  });

  it("can't be confirmed while it has no lines", async () => {
    fakeApi({ ...names, 'GET /api/sales-orders/{id}': () => json(200, { ...draft, lines: [] }) });
    renderApp(one, [Roles.Sales]);

    expect(await screen.findByText('No lines yet.')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Confirm order' })).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Add line' })).toBeInTheDocument();
  });

  it('is read-only for who can only read', async () => {
    fakeApi(routes);
    renderApp(one, [Roles.Production]);

    expect(await screen.findByText('MM-0002 – Chair')).toBeInTheDocument();
    for (const name of ['Add line', 'Change', 'Remove', 'Confirm order']) {
      expect(screen.queryByRole('button', { name })).not.toBeInTheDocument();
    }
  });
});

describe('a confirmed order', () => {
  it('shows what has shipped, what is left and what can be invoiced', async () => {
    fakeApi({ ...names, 'GET /api/sales-orders/{id}': () => json(200, confirmed) });
    renderApp(one, [Roles.Sales]);

    const row = await screen.findByRole('row', { name: /MM-0002/ });
    const cells = within(row).getAllByRole('cell');
    expect(cells.map((cell) => cell.textContent)).toEqual([
      '1',
      'MM-0002 – Chair',
      '40 pcs',
      '25 pcs',
      '15 pcs',
      '10 pcs',
      '₺2,250.50',
      '20%',
    ]);
    expect(await screen.findByText('Deniz Mobilya')).toBeInTheDocument();
  });

  it('says when the order does not exist', async () => {
    fakeApi({
      ...names,
      'GET /api/sales-orders/{id}': () => problem(404, 'sales_order_not_found', 'The sales order does not exist.'),
    });
    renderApp(one, [Roles.Sales]);
    expect(await screen.findByText('The sales order does not exist.')).toBeInTheDocument();
  });
});

describe('order cancellation (P-6)', () => {
  const eligible = { canCancel: true, reasonCode: null, planNo: null };
  const blocked = { canCancel: false, reasonCode: 'sales_cancellation_production_plan', planNo: 'PLAN-42' };
  const unshipped = { ...confirmed, lines: [line] };
  const cancelled = { ...unshipped, status: 'CANCELLED', statusLabel: 'Cancelled' };
  const checkRoute = 'GET /api/sales-orders/{id}/cancellation-eligibility';
  const postRoute = 'POST /api/sales-orders/{id}/cancellation';
  const check = () => screen.findByRole('button', { name: 'Check cancellation' });
  const answer = async (user: ReturnType<typeof userEvent.setup>) =>
    user.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Cancel order' }));

  it('asks first, rechecks, cancels and refreshes the status', async () => {
    const user = userEvent.setup();
    let details = unshipped;
    const server = fakeApi({
      ...names,
      'GET /api/sales-orders/{id}': () => json(200, details),
      [checkRoute]: () => json(200, eligible),
      [postRoute]: () => {
        details = cancelled;
        return json(200, cancelled);
      },
    });
    renderApp(one, [Roles.Sales]);
    await user.click(await check());
    await screen.findByRole('dialog');
    expect(server.writes()).toEqual([]);
    await answer(user);
    await waitFor(() => expect(server.writes()).toHaveLength(1));
    await screen.findByText('Cancelled');
    expect(server.to('GET', '/api/sales-orders/12/cancellation-eligibility')).toHaveLength(2);
    expect(server.writes()[0]?.headers.get('Idempotency-Key')).toBeTruthy();
  });

  it('names the blocking plan and never asks or posts', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...names,
      'GET /api/sales-orders/{id}': () => json(200, unshipped),
      [checkRoute]: () => json(200, blocked),
    });
    renderApp(one, [Roles.Sales]);
    await user.click(await check());
    await screen.findByText(/PLAN-42/);
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(server.writes()).toEqual([]);
  });

  it('refuses stale consent when a plan was linked after the question opened', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...names,
      'GET /api/sales-orders/{id}': () => json(200, unshipped),
      [checkRoute]: [json(200, eligible), json(200, blocked)],
    });
    renderApp(one, [Roles.Sales]);
    await user.click(await check());
    await answer(user);
    await screen.findByText(/PLAN-42/);
    expect(server.writes()).toEqual([]);
  });

  it('shows actual refusal when the command races a new plan, then allows a fresh check', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...names,
      'GET /api/sales-orders/{id}': () => json(200, unshipped),
      [checkRoute]: [json(200, eligible), json(200, eligible), json(200, blocked)],
      [postRoute]: () =>
        problem(409, 'sales_cancellation_production_plan', 'Production plan PLAN-42 blocks cancellation.'),
    });
    renderApp(one, [Roles.Sales]);
    await user.click(await check());
    await answer(user);
    await screen.findByText('Production plan PLAN-42 blocks cancellation.');
    await waitFor(async () => expect(await check()).toBeEnabled());
    await user.click(await check());
    await screen.findByText(/Cancellation is blocked by production plan PLAN-42/);
    expect(server.writes()).toHaveLength(1);
  });

  it('never offers a cancellation to a read-only role', async () => {
    const server = fakeApi({ ...names, 'GET /api/sales-orders/{id}': () => json(200, unshipped) });
    renderApp(one, [Roles.Production]);
    await screen.findByText('SO-2026-0012');
    expect(screen.queryByRole('button', { name: 'Check cancellation' })).not.toBeInTheDocument();
    expect(server.to('GET', '/api/sales-orders/12/cancellation-eligibility')).toEqual([]);
  });
});
