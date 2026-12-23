import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Roles, type Role } from '@/shared/roles';
import { fakeApi, json, page, problem } from '@/test/fake-api';
import { reconnect } from '@/test/reconnect';
import { renderApp } from '@/test/render';

// Goods a customer sends back, with the API's answers faked. The API's rules (SAL-16, SAL-17) have their own tests in
// tests/Erp.IntegrationTests/Sales. The API's day is 22 December 2026, whatever the browser's is.

const chair = { itemId: 20, itemCode: 'MM-0002', itemName: 'Chair', unitLabel: 'pcs', isActive: true };
const table = { ...chair, itemId: 30, itemCode: 'MM-0001', itemName: 'Table' };
const orderLine = (orderLineId: number, lineNo: number, itemId: number) => ({
  orderLineId,
  orderId: 12,
  lineNo,
  itemId,
  quantity: 10,
  unitPrice: 100,
  taxRate: 20,
  progress: {
    orderedQuantity: 10,
    shippedQuantity: 10,
    remainingToShipQuantity: 0,
    availableToInvoiceQuantity: 0,
    canShip: false,
    canInvoice: false,
    isSerialized: itemId === 30,
    shipmentDate: '2026-12-22',
    invoiceAsOfDate: '2026-12-22',
  },
});
const order = {
  orderId: 12,
  orderNo: 'SO-0012',
  customerId: 3,
  orderedOn: '2026-12-01',
  currencyCode: 'TRY',
  status: 'CONFIRMED',
  statusLabel: 'Confirmed',
  lines: [orderLine(71, 1, 20), orderLine(72, 2, 30)],
};
const billed = (orderLineId: number, lineNo: number, itemId: number, quantity: number, returnedQuantity: number) => ({
  lineNo,
  orderLineId,
  itemId,
  quantity,
  unitPrice: 100,
  taxRate: 20,
  subtotalAmount: quantity * 100,
  taxAmount: quantity * 20,
  returnedQuantity,
});
const invoiceWith = (chairsBack = 0, tablesBack = 0) => ({
  invoiceId: 5,
  invoiceNo: 'INV-0005',
  orderId: 12,
  issuedOn: '2026-12-20',
  dueOn: '2027-01-19',
  currencyCode: 'TRY',
  subtotalAmount: 1300,
  taxAmount: 260,
  totalAmount: 1560,
  status: 'ISSUED',
  statusLabel: 'Issued',
  lines: [billed(71, 1, 20, 10, chairsBack), billed(72, 2, 30, 3, tablesBack)],
  creditedAmount: (chairsBack + tablesBack) * 120,
  paidAmount: 0,
  refundedAmount: 0,
  balanceDue: 1560 - (chairsBack + tablesBack) * 120,
});
const units = (...serials: string[]) =>
  json(200, page(serials.map((serialNumber, index) => ({ itemUnitId: index + 1, itemId: 30, serialNumber }))));
const note = {
  creditNoteId: 6,
  creditNoteNo: 'CN-0006',
  invoiceId: 5,
  issuedOn: '2026-12-22',
  reason: 'Scratched',
  subtotalAmount: 200,
  taxAmount: 40,
  currencyCode: 'TRY',
  returns: [{ returnId: 9, orderLineId: 72, locationId: 1, quantity: 2, movementId: 500 }],
};

const returnsPath = '/api/sales-orders/12/invoices/5/returns';
const invoiceRoute = 'GET /api/sales-orders/{orderId}/invoices/{invoiceId}';
const returnRoute = 'POST /api/sales-orders/{orderId}/invoices/{invoiceId}/returns';
const creditNotesRoute = 'GET /api/sales-orders/{orderId}/invoices/{invoiceId}/credit-notes';

function returnsApi(more: Parameters<typeof fakeApi>[0] = {}) {
  return fakeApi({
    'GET /api/customers': () => json(200, page([{ customerId: 3, customerName: 'Deniz Mobilya', isActive: true }])),
    'GET /api/items': () => json(200, page([chair, table])),
    'GET /api/stock-locations': () =>
      json(
        200,
        page([
          { locationId: 1, locationCode: 'WH-01', locationName: 'Main', isActive: true },
          { locationId: 2, locationCode: 'WH-02', locationName: 'Closed', isActive: false },
        ]),
      ),
    'GET /api/sales-orders/{id}': () => json(200, order),
    'GET /api/item-units': () => units('T-1', 'T-2', 'T-3'),
    [invoiceRoute]: () => json(200, invoiceWith()),
    'GET /api/sales-orders/{orderId}/invoices/{invoiceId}/payments': () => json(200, page([])),
    [creditNotesRoute]: () => json(200, page([])),
    ...more,
  });
}
type User = ReturnType<typeof userEvent.setup>;
const openForm = (roles: Role[] = [Roles.Sales]) => renderApp('/sales/orders/12/invoices/5/return', roles);
const submit = () => screen.getByRole('button', { name: 'Record return' });
async function fill(user: User, number = 'CN-0006') {
  await user.type(await screen.findByLabelText('Credit note number'), number);
  await user.type(screen.getByLabelText('Reason'), 'Scratched');
  await user.selectOptions(screen.getByLabelText('Put in stock at'), await screen.findByText('WH-01 – Main'));
}
async function answer(user: User) {
  const button = within(screen.getByRole('dialog')).getByRole('button', { name: 'Record return' });
  await waitFor(() => expect(button).toBeEnabled());
  await user.click(button);
}

const priceCredit = {
  ...note,
  creditNoteId: 30,
  creditNoteNo: 'WRONG-DISCOUNT',
  subtotalAmount: 150,
  taxAmount: 30,
  returns: [],
};
const capMessage = /^An earlier financial credit may limit the net amount or VAT/;

describe('checking financial credits before a physical return', () => {
  it('warns on the 200 + 40 invoice before returning one unit after a mistaken 150 + 30 price credit', async () => {
    const user = userEvent.setup();
    const server = returnsApi({
      [invoiceRoute]: () =>
        json(200, {
          ...invoiceWith(),
          subtotalAmount: 200,
          taxAmount: 40,
          totalAmount: 240,
          creditedAmount: 180,
          balanceDue: 60,
          lines: [billed(71, 1, 20, 2, 0)],
        }),
      [creditNotesRoute]: () => json(200, page([priceCredit])),
    });
    openForm();
    await fill(user);
    await user.type(screen.getByLabelText('1. MM-0002 – Chair'), '1');
    await waitFor(() => expect(submit()).toBeEnabled());
    await user.click(submit());

    const confirmation = screen.getByRole('dialog', { name: 'Record CN-0006?' });
    expect(within(confirmation).getByText(capMessage)).toHaveTextContent(
      'close this dialog and reverse that credit note before recording the return',
    );
    expect(within(confirmation).queryByText(/will credit 50/)).not.toBeInTheDocument(); // the warning is not a quote
    expect(server.writes()).toEqual([]);
    await user.click(within(confirmation).getByRole('button', { name: 'Cancel' }));
    expect(server.writes()).toEqual([]);
  });

  it('ignores reversed financial notes and notes tied to physical returns', async () => {
    const user = userEvent.setup();
    const server = returnsApi({
      [creditNotesRoute]: () =>
        json(200, page([note, priceCredit, { ...priceCredit, creditNoteId: 31, reversesCreditNoteId: 30 }])),
      [returnRoute]: () => json(201, {}),
    });
    openForm();
    await fill(user);
    await user.type(screen.getByLabelText('1. MM-0002 – Chair'), '1');
    await waitFor(() => expect(submit()).toBeEnabled());
    await user.click(submit());
    expect(within(screen.getByRole('dialog')).queryByText(capMessage)).not.toBeInTheDocument();
    await answer(user);
    await waitFor(() => expect(server.writes()).toHaveLength(1));
  });

  it('requires fresh confirmation if a financial credit is added after the dialog opens', async () => {
    const user = userEvent.setup();
    let notes: unknown[] = [];
    const server = returnsApi({
      [creditNotesRoute]: () => json(200, page(notes)),
      [returnRoute]: () => json(201, {}),
    });
    openForm();
    await fill(user);
    await user.type(screen.getByLabelText('1. MM-0002 – Chair'), '1');
    await waitFor(() => expect(submit()).toBeEnabled());
    await user.click(submit());
    expect(within(screen.getByRole('dialog')).queryByText(capMessage)).not.toBeInTheDocument();

    notes = [priceCredit];
    await answer(user);
    expect(await screen.findByText(/earlier financial credits changed/i)).toBeInTheDocument();
    expect(server.writes()).toEqual([]);
    expect(within(screen.getByRole('dialog')).getByText(capMessage)).toBeInTheDocument();
    await answer(user);
    await waitFor(() => expect(server.writes()).toHaveLength(1));
  });

  it.each([
    [false, false],
    [true, false],
    [false, true],
    [true, true],
  ])(
    'does not repeat warnings for 3-second successful history (wait=%s, credits=%s)',
    async (waitForRead, positive) => {
      const user = userEvent.setup();
      let reads = 0;
      const server = returnsApi({
        [creditNotesRoute]: async () => {
          if (++reads > 1) await new Promise((resolve) => setTimeout(resolve, 3000));
          return json(200, page(positive ? [priceCredit] : []));
        },
        [returnRoute]: () => json(201, {}),
      });
      openForm();
      await fill(user);
      await user.type(screen.getByLabelText('1. MM-0002 – Chair'), '1');
      await waitFor(() => expect(submit()).toBeEnabled());
      await user.click(submit());
      await answer(user);
      expect(
        await screen.findByText(/credit history could not be checked/i, {}, { timeout: 3500 }),
      ).toBeInTheDocument();
      expect(screen.queryByText(/earlier financial credits changed/i)).not.toBeInTheDocument();
      expect(server.writes()).toEqual([]);
      if (waitForRead) await new Promise((resolve) => setTimeout(resolve, 1300));
      await answer(user);
      await waitFor(() => expect(server.writes()).toHaveLength(1), { timeout: 3500 });
    },
    15000,
  );

  it('shows newly checked positive IDs after an unknown warning, then requires a new confirmation for different IDs', async () => {
    const user = userEvent.setup();
    let notes: unknown[] | null = null;
    const server = returnsApi({
      [creditNotesRoute]: () => (notes === null ? problem(503, 'unavailable', 'Not now') : json(200, page(notes))),
      [returnRoute]: () => json(201, {}),
    });
    openForm();
    await fill(user);
    await user.type(screen.getByLabelText('1. MM-0002 – Chair'), '1');
    await waitFor(() => expect(submit()).toBeEnabled());
    await user.click(submit());
    expect(within(screen.getByRole('dialog')).getByText(/credit history could not be checked/i)).toBeInTheDocument();
    notes = [priceCredit];
    await answer(user);
    expect(await screen.findByText(capMessage)).toBeInTheDocument();
    expect(screen.queryByText(/earlier financial credits changed/i)).not.toBeInTheDocument();
    expect(server.writes()).toEqual([]);

    notes = [{ ...priceCredit, creditNoteId: 32 }];
    await answer(user);
    expect(await screen.findByText(/earlier financial credits changed/i)).toBeInTheDocument();
    expect(server.writes()).toEqual([]);
    await answer(user);
    await waitFor(() => expect(server.writes()).toHaveLength(1));
  });

  it('requires explicit confirmation of the fallback warning but does not block a valid return on history failure', async () => {
    const user = userEvent.setup();
    let available = true;
    const server = returnsApi({
      [creditNotesRoute]: () => (available ? json(200, page([])) : problem(503, 'unavailable', 'Not now')),
      [returnRoute]: () => json(201, {}),
    });
    openForm();
    await fill(user);
    await user.type(screen.getByLabelText('1. MM-0002 – Chair'), '1');
    await waitFor(() => expect(submit()).toBeEnabled());
    await user.click(submit());
    available = false;
    await answer(user);
    expect(await screen.findByText(/credit history could not be checked/i)).toBeInTheDocument();
    expect(screen.queryByText(/earlier financial credits changed/i)).not.toBeInTheDocument();
    expect(server.writes()).toEqual([]);
    expect(within(screen.getByRole('dialog')).getByText(/credit history could not be checked/i)).toBeInTheDocument();
    expect(server.writes()).toEqual([]);
    await answer(user);
    await waitFor(() => expect(server.writes()).toHaveLength(1));
  });
});

describe('returning goods', () => {
  it('sends back exactly the ticked units and the typed quantities, after asking', async () => {
    const user = userEvent.setup();
    const server = returnsApi({ [returnRoute]: () => json(201, {}) });
    openForm();
    await fill(user);
    expect(screen.getByLabelText('Day they came back')).toHaveValue('2026-12-22');
    expect(screen.queryByRole('option', { name: 'WH-02 – Closed' })).not.toBeInTheDocument();
    const tables = await screen.findByRole('group', { name: '2. MM-0001 – Table' });
    expect(server.to('GET', '/api/item-units')[0]!.query.get('orderLineId')).toBe('72');
    for (const name of ['T-3', 'T-1']) await user.click(within(tables).getByRole('checkbox', { name }));
    await user.type(screen.getByLabelText('1. MM-0002 – Chair'), '4');
    await user.click(submit());
    expect(server.writes()).toEqual([]); // it asks first
    expect(screen.getByRole('dialog', { name: 'Record CN-0006?' })).toBeInTheDocument();
    await answer(user);

    expect(await screen.findByRole('heading', { name: 'INV-0005' })).toBeInTheDocument();
    expect(server.to('POST', returnsPath)[0]!.body).toEqual({
      creditNoteNo: 'CN-0006',
      returnedOn: '2026-12-22',
      reason: 'Scratched',
      lines: [
        { orderLineId: 71, locationId: 1, quantity: 4 },
        { orderLineId: 72, locationId: 1, quantity: 2, serialNumbers: ['T-1', 'T-3'] },
      ],
    });
  });

  it('says what is wrong at its field, and sends nothing', async () => {
    const user = userEvent.setup();
    const server = returnsApi({ [invoiceRoute]: () => json(200, invoiceWith(7, 2)) });
    openForm();
    await screen.findByRole('group', { name: '2. MM-0001 – Table' });
    await waitFor(() => expect(submit()).toBeEnabled());
    await user.click(submit());
    expect(screen.getAllByText('Fill this in.')).toHaveLength(3); // number, reason, location
    expect(screen.getByRole('alert')).toHaveTextContent('Choose what came back on at least one line.');

    await fill(user);
    expect(screen.queryByText('Fill this in.')).not.toBeInTheDocument(); // each goes as its field is filled in
    await user.type(screen.getByLabelText('1. MM-0002 – Chair'), '3.5'); // 3 are left of the 10
    for (const name of ['T-1', 'T-2']) await user.click(screen.getByRole('checkbox', { name })); // 1 is left of the 3
    const day = screen.getByLabelText('Day they came back');
    await user.clear(day);
    await user.type(day, '2026-12-19');
    await user.click(submit());
    expect(screen.getByText('No more than 3 pcs.')).toBeInTheDocument();
    expect(screen.getByText('No more than 1 pcs.')).toBeInTheDocument();
    expect(screen.getByText('The invoice is dated Dec 20, 2026.')).toBeInTheDocument();
    await user.clear(day);
    await user.type(day, '2026-12-23');
    await user.click(submit());
    expect(screen.getByText('This day is still to come.')).toBeInTheDocument();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(server.writes()).toEqual([]);
  });

  it('is not sent when the invoice left no room for it while it asked', async () => {
    const user = userEvent.setup();
    let details = invoiceWith();
    const server = returnsApi({ [invoiceRoute]: () => json(200, details), [returnRoute]: () => json(201, {}) });
    openForm();
    await fill(user);
    await user.type(screen.getByLabelText('1. MM-0002 – Chair'), '4');
    await waitFor(() => expect(submit()).toBeEnabled());
    await user.click(submit());
    details = invoiceWith(8);
    reconnect();
    await screen.findByText(/^Up to 2 pcs can come back/);
    await answer(user);
    expect(screen.getByText('No more than 2 pcs.')).toBeInTheDocument();
    expect(server.writes()).toEqual([]);
  });

  it('asks again when the return is no longer the one that was confirmed', async () => {
    const user = userEvent.setup();
    let details = invoiceWith();
    const server = returnsApi({ [invoiceRoute]: () => json(200, details), [returnRoute]: () => json(201, {}) });
    openForm();
    await fill(user);
    await user.type(screen.getByLabelText('1. MM-0002 – Chair'), '4');
    await user.click(await screen.findByRole('checkbox', { name: 'T-1' }));
    await waitFor(() => expect(submit()).toBeEnabled());
    await user.click(submit());
    details = invoiceWith(10); // all the chairs came back meanwhile: that line is gone from the form
    reconnect();
    await waitFor(() => expect(screen.queryByLabelText('1. MM-0002 – Chair')).not.toBeInTheDocument());
    await answer(user);
    expect(await screen.findByText(/^The invoice changed while this was open/)).toBeInTheDocument();
    expect(server.writes()).toEqual([]);

    await user.click(submit());
    await answer(user);
    await waitFor(() => expect(server.writes()).toHaveLength(1));
    expect(server.writes()[0]!.body).toMatchObject({ lines: [{ orderLineId: 72, serialNumbers: ['T-1'] }] });
  });

  it('keeps a unit that came back meanwhile in sight until it is unticked', async () => {
    const user = userEvent.setup();
    let out = units('T-1', 'T-2');
    const server = returnsApi({
      'GET /api/item-units': () => out,
      [returnRoute]: [problem(409, 'item_unit_not_with_customer', 'T-1 is not with the customer.'), json(201, {})],
    });
    openForm();
    await fill(user);
    await user.click(await screen.findByRole('checkbox', { name: 'T-1' }));
    out = units('T-2');
    await user.click(submit());
    await answer(user);
    expect(await screen.findByText('T-1 is not with the customer.')).toBeInTheDocument();
    const gone = await screen.findByRole('checkbox', { name: 'T-1 · already back' });
    await waitFor(() => expect(submit()).toBeEnabled());
    await user.click(submit());
    expect(screen.getByText('Already back: T-1. Untick what came back earlier.')).toBeInTheDocument();
    expect(server.writes()).toHaveLength(1);

    await user.click(gone);
    await user.click(screen.getByRole('checkbox', { name: 'T-2' }));
    await user.click(submit());
    await answer(user);
    await waitFor(() => expect(server.writes()).toHaveLength(2));
    expect(server.writes()[1]!.body).toMatchObject({ lines: [{ serialNumbers: ['T-2'] }] });
  });

  it('shows a taken credit note number at its field', async () => {
    const user = userEvent.setup();
    returnsApi({ [returnRoute]: () => problem(409, 'sales_credit_no_taken', 'Taken.') });
    openForm();
    await fill(user);
    await user.click(await screen.findByRole('checkbox', { name: 'T-1' }));
    await user.click(submit());
    await answer(user);
    await waitFor(() =>
      expect(screen.getByLabelText('Credit note number')).toHaveAccessibleDescription(
        /Another credit note already has this number\.$/,
      ),
    );
    expect(screen.getByRole('checkbox', { name: 'T-1' })).toBeChecked();
  });

  it('comes back after a reload when no answer arrived, and sends the same request again', async () => {
    const user = userEvent.setup();
    let details = invoiceWith();
    let out = units('T-1');
    const server = returnsApi({
      [invoiceRoute]: () => json(200, details),
      'GET /api/item-units': () => out,
      [returnRoute]: ['no answer', json(201, {})],
    });
    const { unmount } = openForm();
    await fill(user);
    await user.click(await screen.findByRole('checkbox', { name: 'T-1' }));
    await user.click(submit());
    await answer(user);
    await screen.findByRole('button', { name: 'Retry' });
    unmount();
    details = invoiceWith(10, 3); // it was saved after all, and the rest came back since
    out = units();
    openForm();
    expect(await screen.findByRole('checkbox', { name: 'T-1' })).toBeChecked();
    expect(screen.getByLabelText('Credit note number')).toHaveValue('CN-0006');
    await user.click(await screen.findByRole('button', { name: 'Retry' }));
    await screen.findByRole('heading', { name: 'INV-0005' });
    const [first, second] = server.to('POST', returnsPath);
    expect(second!.body).toEqual(first!.body);
    expect(second!.headers.get('Idempotency-Key')).toBe(first!.headers.get('Idempotency-Key'));
  });

  it("can't be sent while the units or the invoice are being read again", async () => {
    const user = userEvent.setup();
    let reads = 0;
    const server = returnsApi({ 'GET /api/item-units': () => (++reads === 1 ? units('T-1') : 'never') });
    openForm();
    await fill(user);
    await user.click(await screen.findByRole('checkbox', { name: 'T-1' }));
    reconnect();
    await waitFor(() => expect(submit()).toBeDisabled());
    await user.type(screen.getByLabelText('Reason'), '{Enter}');
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(server.writes()).toEqual([]);
  });

  it('says so when nothing can come back, and sends someone who only reads back to the invoice', async () => {
    returnsApi({ [invoiceRoute]: () => json(200, invoiceWith(10, 3)) });
    const { unmount } = openForm();
    expect(await screen.findByText('Nothing on this invoice can come back.')).toBeInTheDocument();
    unmount();
    openForm([Roles.Production]);
    expect(await screen.findByRole('heading', { name: 'INV-0005' })).toBeInTheDocument();
  });
});

describe('what came back on an invoice', () => {
  const open = (roles: Role[] = [Roles.Sales]) => renderApp('/sales/orders/12/invoices/5', roles);

  it('lists each credit note with its goods, serial numbers and amounts', async () => {
    const server = returnsApi({
      [invoiceRoute]: () => json(200, invoiceWith(0, 2)),
      [creditNotesRoute]: () => json(200, page([note])),
      'GET /api/item-units': () => units('T-1', 'T-3'),
    });
    open([Roles.Production]);
    const row = (await screen.findByText('CN-0006')).closest('tr')!;
    await waitFor(() => expect(row).toHaveTextContent('2 pcs MM-0001 – Table (T-1, T-3) to WH-01'));
    expect(server.to('GET', '/api/item-units')[0]!.query.get('returnId')).toBe('9');
    for (const text of ['Dec 22, 2026', 'Scratched', '₺200.00', '₺40.00']) expect(row).toHaveTextContent(text);
    expect(screen.getByRole('columnheader', { name: 'Returned' })).toBeInTheDocument();
    expect(screen.getByText('Credited').nextElementSibling).toHaveTextContent('₺240.00');
    expect(screen.queryByRole('link', { name: 'Return goods' })).not.toBeInTheDocument();
  });

  it('offers a return only while something can come back', async () => {
    let details = invoiceWith();
    returnsApi({ [invoiceRoute]: () => json(200, details) });
    const { unmount } = open();
    expect(await screen.findByRole('link', { name: 'Return goods' })).toHaveAttribute(
      'href',
      '/sales/orders/12/invoices/5/return',
    );
    expect(screen.queryByRole('region', { name: 'Returns and credit notes' })).not.toBeInTheDocument();
    unmount();
    details = invoiceWith(10, 3);
    open();
    await screen.findByRole('heading', { name: 'INV-0005' });
    expect(screen.queryByRole('link', { name: 'Return goods' })).not.toBeInTheDocument();
  });
});
