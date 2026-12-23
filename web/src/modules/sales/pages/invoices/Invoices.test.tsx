import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { webcrypto } from 'node:crypto';
beforeEach(() => vi.stubGlobal('crypto', webcrypto));
import { Roles, type Role } from '@/shared/roles';
import { fakeApi, json, page, problem, type Reply } from '@/test/fake-api';
import { reconnect } from '@/test/reconnect';
import { renderApp } from '@/test/render';

// Invoicing an order and getting paid, with the API's answers faked. The API's rules (SAL-9 to SAL-13) have their own
// tests in tests/Erp.IntegrationTests/Sales. The API's day is 22 December 2026, whatever the browser's is.

const chair = { itemId: 20, itemCode: 'MM-0002', itemName: 'Chair', unitLabel: 'pcs', isActive: true };
const desk = { ...chair, itemId: 40, itemCode: 'MM-0003', itemName: 'Desk' };
const line = (orderLineId: number, lineNo: number, itemId: number, toInvoice: number) => ({
  orderLineId,
  orderId: 12,
  lineNo,
  itemId,
  quantity: 40,
  unitPrice: 100,
  taxRate: 20,
  progress: {
    orderedQuantity: 40,
    shippedQuantity: 10,
    remainingToShipQuantity: 30,
    availableToInvoiceQuantity: toInvoice,
    canShip: true,
    canInvoice: toInvoice > 0,
    isSerialized: false,
    shipmentDate: '2026-12-22',
    invoiceAsOfDate: '2026-12-22',
  },
});
const order = (...lines: ReturnType<typeof line>[]) => ({
  orderId: 12,
  orderNo: 'SO-0012',
  customerId: 3,
  orderedOn: '2026-12-01',
  currencyCode: 'TRY',
  status: 'CONFIRMED',
  statusLabel: 'Confirmed',
  lines: lines.length > 0 ? lines : [line(71, 1, 20, 10), line(72, 2, 40, 4)],
});
const invoice = {
  invoiceId: 5,
  invoiceNo: 'INV-0005',
  orderId: 12,
  issuedOn: '2026-12-20',
  dueOn: '2027-01-19',
  currencyCode: 'TRY',
  subtotalAmount: 1000,
  taxAmount: 200,
  totalAmount: 1200,
  status: 'ISSUED',
  statusLabel: 'Issued',
  lines: [
    {
      lineNo: 1,
      orderLineId: 71,
      itemId: 20,
      quantity: 10,
      unitPrice: 100,
      taxRate: 20,
      subtotalAmount: 1000,
      taxAmount: 200,
      returnedQuantity: 0,
    },
  ],
  creditedAmount: 0,
  paidAmount: 0,
  refundedAmount: 0,
  balanceDue: 1200,
};
const payment = {
  paymentId: 8,
  paymentNo: 'PAY-0008',
  invoiceId: 5,
  paidOn: '2026-12-21',
  amount: 500,
  currencyCode: 'TRY',
  paymentType: 'PAYMENT',
  paymentTypeLabel: 'Payment',
  reversesPaymentId: null,
};
const partlyPaid = { ...invoice, paidAmount: 500, balanceDue: 700 };

const invoicesPath = '/api/sales-orders/12/invoices';
const invoicesRoute = 'GET /api/sales-orders/{orderId}/invoices';
const invoiceRoute = 'GET /api/sales-orders/{orderId}/invoices/{invoiceId}';
const paymentsRoute = 'GET /api/sales-orders/{orderId}/invoices/{invoiceId}/payments';
const creditNotesRoute = 'GET /api/sales-orders/{orderId}/invoices/{invoiceId}/credit-notes';
const refundRoute = 'POST /api/sales-orders/{orderId}/invoices/{invoiceId}/refunds';
const issueRoute = 'POST /api/sales-orders/{orderId}/invoices';
const payRoute = 'POST /api/sales-orders/{orderId}/invoices/{invoiceId}/payments';
const takeBackRoute = 'POST /api/sales-orders/{orderId}/invoices/{invoiceId}/payments/{paymentId}/reverse';

function salesApi(more: Parameters<typeof fakeApi>[0] = {}) {
  return fakeApi({
    'GET /api/customers': () => json(200, page([{ customerId: 3, customerName: 'Deniz Mobilya', isActive: true }])),
    'GET /api/items': () => json(200, page([chair, desk])),
    'GET /api/employees': () => json(200, page([])),
    'GET /api/stock-locations': () => json(200, page([])),
    'GET /api/sales-orders/{id}': () => json(200, order()),
    'GET /api/sales-orders/{orderId}/shipment-documents': () => json(200, []),
    [invoicesRoute]: () => json(200, page([])),
    [invoiceRoute]: () => json(200, invoice),
    [paymentsRoute]: () => json(200, page([])),
    [creditNotesRoute]: () => json(200, page([])),
    ...more,
  });
}
type User = ReturnType<typeof userEvent.setup>;

describe("an order's invoices", () => {
  const open = (roles: Role[]) => renderApp('/sales/orders/12', roles);
  const section = () => screen.findByRole('region', { name: 'Invoices' });

  it('lists each with what is due, links to it, and offers a new one while something can be invoiced', async () => {
    salesApi({ [invoicesRoute]: () => json(200, page([partlyPaid])) });
    open([Roles.Sales]);
    const link = await within(await section()).findByRole('link', { name: 'INV-0005' });
    expect(link).toHaveAttribute('href', '/sales/orders/12/invoices/5');
    for (const text of ['Dec 20, 2026', 'Jan 19, 2027', '₺1,200.00', '₺500.00', '₺700.00', 'Issued'])
      expect(within(link.closest('tr')!).getByText(text)).toBeInTheDocument();
    expect(within(await section()).getByRole('link', { name: 'New invoice' })).toHaveAttribute(
      'href',
      '/sales/orders/12/invoices/new',
    );
  });

  it.each([
    ['nothing is left to invoice', [Roles.Sales], order(line(71, 1, 20, 0))],
    ['the role only reads', [Roles.Production], order()],
  ])('offers no new one when %s', async (_, roles, details) => {
    salesApi({ 'GET /api/sales-orders/{id}': () => json(200, details) });
    open(roles);
    expect(await within(await section()).findByText('Nothing invoiced yet.')).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'New invoice' })).not.toBeInTheDocument();
  });

  it('is not there for a draft', async () => {
    salesApi({ 'GET /api/sales-orders/{id}': () => json(200, { ...order(), status: 'DRAFT', statusLabel: 'Draft' }) });
    open([Roles.Sales]);
    expect(await screen.findByRole('heading', { name: 'SO-0012' })).toBeInTheDocument();
    expect(screen.queryByRole('region', { name: 'Invoices' })).not.toBeInTheDocument();
  });
});

describe('a recorded payment receipt', () => {
  const receiptRoute = 'GET /api/sales-orders/{orderId}/invoices/{invoiceId}/payments/{paymentId}';
  const link = '/sales/orders/12/invoices/5/payments/8';

  it('opens the exact receipt from the invoice and uses only GET on a fresh visit', async () => {
    const server = salesApi({
      [paymentsRoute]: () => json(200, page([payment])),
      [receiptRoute]: () => json(200, payment),
    });
    const user = userEvent.setup();
    const view = renderApp('/sales/orders/12/invoices/5', [Roles.Sales]);
    const details = await screen.findByRole('link', { name: 'PAY-0008' });
    expect(details).toHaveAttribute('href', link);
    await user.click(details);
    expect(await screen.findByRole('heading', { name: 'Payment receipt' })).toBeInTheDocument();
    expect(await screen.findByText('PAY-0008')).toBeInTheDocument();
    expect(screen.getByText('₺500.00')).toBeInTheDocument();
    view.unmount();
    renderApp(link, [Roles.Sales]);
    expect(await screen.findByText('PAY-0008')).toBeInTheDocument();
    expect(server.to('GET', invoicesPath + '/5/payments/8')).toHaveLength(2);
    expect(server.writes()).toHaveLength(0);
  });

  it('uses all three IDs and never renders a receipt on a mismatched invoice', async () => {
    const server = salesApi({
      [receiptRoute]: () => problem(404, 'sales_payment_not_found', 'Payment not found.'),
    });
    renderApp('/sales/orders/12/invoices/6/payments/8', [Roles.Sales]);
    expect(await screen.findByText('Payment not found.')).toBeInTheDocument();
    expect(screen.queryByText('PAY-0008')).not.toBeInTheDocument();
    expect(server.to('GET', invoicesPath + '/6/payments/8')).toHaveLength(1);
    expect(server.writes()).toHaveLength(0);
  });

  it('does not show a late first response on a different receipt route', async () => {
    let reply!: (response: Response) => void;
    const pending = new Promise<Response>((resolve) => (reply = resolve));
    const server = salesApi({
      [receiptRoute]: (call) =>
        call.path.endsWith('/8') ? pending : json(200, { ...payment, paymentId: 9, paymentNo: 'PAY-0009' }),
    });
    const { router } = renderApp(link, [Roles.Sales]);
    await waitFor(() => expect(server.to('GET', invoicesPath + '/5/payments/8')).toHaveLength(1));
    await router.navigate('/sales/orders/12/invoices/5/payments/9');
    expect(await screen.findByText('PAY-0009')).toBeInTheDocument();
    reply(json(200, payment));
    await pending;
    expect(screen.queryByText('PAY-0008')).not.toBeInTheDocument();
    expect(screen.getByText('PAY-0009')).toBeInTheDocument();
    expect(server.writes()).toHaveLength(0);
  });
});

describe('a new invoice', () => {
  const open = (roles: Role[] = [Roles.Sales]) => renderApp('/sales/orders/12/invoices/new', roles);
  const chairs = () => screen.findByLabelText('1. MM-0002 – Chair');
  const issue = (user: User) => user.click(screen.getByRole('button', { name: 'Issue invoice' }));
  async function answer(user: User, button = 'Issue invoice') {
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: button }));
  }

  it("covers all that has shipped, on the API's day, and opens once issued", async () => {
    const user = userEvent.setup();
    const server = salesApi({ [issueRoute]: () => json(201, invoice) });
    open();
    expect(await chairs()).toHaveValue('10');
    expect(screen.getByLabelText('2. MM-0003 – Desk')).toHaveValue('4');
    expect(await chairs()).toHaveAccessibleDescription(
      '10 pcs can be invoiced, at ₺100.00 each plus 20% tax. Clear it to leave the line out.',
    );
    expect(screen.getByLabelText('Invoice date')).toHaveValue('2026-12-22');
    expect(screen.getByLabelText('Due date')).toHaveValue('2027-01-21');

    await user.type(screen.getByLabelText('Invoice number'), ' INV-0005 ');
    await user.clear(await chairs());
    await user.type(await chairs(), '6');
    await user.clear(screen.getByLabelText('2. MM-0003 – Desk')); // left for another invoice
    await issue(user);
    expect(screen.getByRole('dialog', { name: 'Issue INV-0005?' })).toBeInTheDocument();
    expect(server.writes()).toEqual([]);
    await answer(user);

    expect(await screen.findByRole('heading', { name: 'INV-0005' })).toBeInTheDocument();
    expect(server.writes().map((call) => call.body)).toEqual([
      {
        invoiceNo: 'INV-0005',
        issuedOn: '2026-12-22',
        dueOn: '2027-01-21',
        lines: [{ orderLineId: 71, quantity: 6 }],
      },
    ]);
  });

  it('says what is wrong at its field, and sends nothing', async () => {
    const user = userEvent.setup();
    const server = salesApi();
    open();
    await user.clear(await chairs());
    await user.type(await chairs(), '11');
    for (const [label, day] of [
      ['Invoice date', '2026-12-23'],
      ['Due date', '2026-12-22'],
    ] as const) {
      await user.clear(screen.getByLabelText(label));
      await user.type(screen.getByLabelText(label), day);
    }
    await issue(user);
    expect(screen.getByLabelText('Invoice number')).toHaveAccessibleDescription(/Fill this in\.$/);
    expect(await chairs()).toHaveAccessibleDescription(/From 0 to 10 pcs\.$/);
    expect(screen.getByLabelText('Invoice date')).toHaveAccessibleDescription(/This day is still to come\.$/);
    expect(screen.getByLabelText('Due date')).toHaveAccessibleDescription(/Not before the invoice date\.$/);

    await user.clear(await chairs());
    await user.clear(screen.getByLabelText('2. MM-0003 – Desk'));
    await issue(user);
    expect(screen.getByRole('alert')).toHaveTextContent('Type a quantity for at least one line.');
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(server.writes()).toEqual([]);
  });

  it('shows a taken number at its field, keeps the rest and reads the order again', async () => {
    const user = userEvent.setup();
    let details = order();
    salesApi({
      'GET /api/sales-orders/{id}': () => json(200, details),
      [issueRoute]: () => problem(409, 'sales_invoice_no_taken', 'That invoice number is already in use.'),
    });
    open();
    await user.type(await screen.findByLabelText('Invoice number'), 'INV-0005');
    details = order(line(71, 1, 20, 8), line(72, 2, 40, 4));
    await issue(user);
    await answer(user);
    await waitFor(() =>
      expect(screen.getByLabelText('Invoice number')).toHaveAccessibleDescription(
        /Another invoice already has this number\.$/,
      ),
    );
    expect(screen.getByLabelText('Invoice number')).toHaveValue('INV-0005');
    await waitFor(async () => expect(await chairs()).toHaveValue('8')); // untouched, so it follows the order
  });

  it('is checked again when the order changed while it asked, and not sent if it no longer fits', async () => {
    const user = userEvent.setup();
    let details = order();
    const server = salesApi({ 'GET /api/sales-orders/{id}': () => json(200, details) });
    open();
    await user.type(await screen.findByLabelText('Invoice number'), 'INV-0005');
    await user.clear(await chairs());
    await user.type(await chairs(), '9');
    await issue(user);

    details = order(line(71, 1, 20, 3), line(72, 2, 40, 4)); // a shipment was reversed
    reconnect();
    await screen.findByText(/^3 pcs can be invoiced/);
    await waitFor(() =>
      expect(within(screen.getByRole('dialog')).getByRole('button', { name: 'Issue invoice' })).toBeEnabled(),
    );
    await answer(user);
    expect(await chairs()).toHaveAccessibleDescription(/From 0 to 3 pcs\.$/);
    expect(server.writes()).toEqual([]);
  });

  it('asks again when the order changed the invoice while the question was open', async () => {
    const user = userEvent.setup();
    let details = order();
    const server = salesApi({
      'GET /api/sales-orders/{id}': () => json(200, details),
      [issueRoute]: () => json(201, invoice),
    });
    open();
    await user.type(await screen.findByLabelText('Invoice number'), 'INV-0005'); // the quantities stay as offered
    await issue(user);
    details = order(line(71, 1, 20, 20), line(72, 2, 40, 4)); // more has shipped
    reconnect();
    await screen.findByText(/^20 pcs can be invoiced/);
    await waitFor(() =>
      expect(within(screen.getByRole('dialog')).getByRole('button', { name: 'Issue invoice' })).toBeEnabled(),
    );
    await answer(user);
    expect(await screen.findByText(/^The order changed while this was open/)).toBeInTheDocument();
    expect(await chairs()).toHaveValue('20');
    expect(server.writes()).toEqual([]);

    await issue(user);
    expect(screen.queryByText(/^The order changed while this was open/)).not.toBeInTheDocument();
    await answer(user);
    await screen.findByRole('heading', { name: 'INV-0005' });
    expect(server.writes()[0]!.body).toMatchObject({ lines: [{ quantity: 20 }, { quantity: 4 }] });
  });

  it('keeps the offered and the typed quantities when the language changes', async () => {
    const user = userEvent.setup();
    const server = salesApi({
      'GET /api/sales-orders/{id}': () => json(200, order(line(71, 1, 20, 1.125), line(72, 2, 40, 4))),
      [issueRoute]: () => json(201, invoice),
    });
    open();
    await user.type(await screen.findByLabelText('Invoice number'), 'INV-0005');
    const desks = screen.getByLabelText('2. MM-0003 – Desk');
    await user.clear(desks);
    await user.type(desks, '2.125');
    expect(await chairs()).toHaveValue('1.125');

    const language = screen.getByLabelText('Language');
    await user.selectOptions(language, 'Türkçe');
    await waitFor(async () => expect(await chairs()).toHaveValue('1,125'));
    expect(desks).toHaveValue('2,125');
    await user.selectOptions(language, 'English');
    await waitFor(async () => expect(await chairs()).toHaveValue('1.125'));
    await user.selectOptions(language, 'Türkçe');
    await user.click(await screen.findByRole('button', { name: 'Faturayı kes' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Faturayı kes' }));
    await waitFor(() => expect(server.writes()).toHaveLength(1));
    expect(server.writes()[0]!.body).toMatchObject({ lines: [{ quantity: 1.125 }, { quantity: 2.125 }] });
  });

  it("can't be sent while the order is being read again, not even from the open question", async () => {
    const user = userEvent.setup();
    let reads = 0;
    const server = salesApi({
      'GET /api/sales-orders/{id}': () => (++reads === 1 ? json(200, order()) : 'never'),
    });
    open();
    await user.type(await screen.findByLabelText('Invoice number'), 'INV-0005');
    await issue(user);
    reconnect();
    const confirm = within(screen.getByRole('dialog')).getByRole('button', { name: 'Issue invoice' });
    await waitFor(() => expect(confirm).toBeDisabled());
    await answer(user, 'Cancel');
    await user.type(screen.getByLabelText('Invoice number'), '{Enter}');
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(server.writes()).toEqual([]);
  });

  it('comes back after a reload when no answer arrived, and sends the same request again', async () => {
    const user = userEvent.setup();
    let details = order();
    const server = salesApi({
      'GET /api/sales-orders/{id}': () => json(200, details),
      [issueRoute]: ['no answer', json(201, invoice)],
    });
    const { unmount } = open();
    await user.type(await screen.findByLabelText('Invoice number'), 'INV-0005');
    await user.clear(screen.getByLabelText('2. MM-0003 – Desk'));
    await issue(user);
    await answer(user);
    await screen.findByRole('button', { name: 'Retry' });
    unmount();

    details = order(line(71, 1, 20, 0), line(72, 2, 40, 4)); // it was saved
    open();
    expect(await chairs()).toHaveValue('10');
    expect(screen.getByLabelText('2. MM-0003 – Desk')).toHaveValue('');
    expect(screen.getByRole('button', { name: 'Issue invoice' })).toBeDisabled();
    await user.click(screen.getByRole('button', { name: 'Retry' }));
    expect(await screen.findByRole('heading', { name: 'INV-0005' })).toBeInTheDocument();
    const [first, second] = server.to('POST', invoicesPath);
    expect(second!.body).toEqual(first!.body);
    expect(second!.headers.get('Idempotency-Key')).toBe(first!.headers.get('Idempotency-Key'));
  });

  it('says so when nothing can be invoiced, and sends someone who only reads back to the order', async () => {
    salesApi({ 'GET /api/sales-orders/{id}': () => json(200, order(line(71, 1, 20, 0))) });
    const { unmount } = open();
    expect(await screen.findByText(/There is nothing to invoice on this order now/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Issue invoice' })).not.toBeInTheDocument();
    unmount();
    open([Roles.Production]);
    expect(await screen.findByRole('heading', { name: 'SO-0012' })).toBeInTheDocument();
  });
});

describe('an invoice', () => {
  const open = (roles: Role[] = [Roles.Sales]) => renderApp('/sales/orders/12/invoices/5', roles);
  const paymentsPath = `${invoicesPath}/5/payments`;
  async function record(user: User) {
    const button = await screen.findByRole('button', { name: 'Record payment' });
    await waitFor(() => expect(button).toBeEnabled());
    await user.click(button);
    return screen.getByRole('dialog', { name: 'Payment for INV-0005' });
  }

  it("shows the API's amounts and its payments, and nothing to do for someone who only reads", async () => {
    salesApi({ [invoiceRoute]: () => json(200, partlyPaid), [paymentsRoute]: () => json(200, page([payment])) });
    open([Roles.Production]);
    expect(await screen.findByRole('heading', { name: 'INV-0005' })).toBeInTheDocument();
    expect(await screen.findByText('Deniz Mobilya')).toBeInTheDocument();
    expect(await screen.findByRole('link', { name: 'SO-0012' })).toHaveAttribute('href', '/sales/orders/12');
    const values = Object.fromEntries(
      screen.getAllByRole('term').map((term) => [term.textContent, term.nextElementSibling!.textContent]),
    );
    expect(values).toMatchObject({
      'Without tax': '₺1,000.00',
      Tax: '₺200.00',
      Total: '₺1,200.00',
      Paid: '₺500.00',
      'Balance due': '₺700.00',
    });
    expect(await screen.findByText('PAY-0008')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Record payment|Take back/ })).not.toBeInTheDocument();
  });

  it('supports a prototype HTTP browser without Web Crypto subtle and still keeps pending payment opaque', async () => {
    vi.stubGlobal('crypto', { getRandomValues: webcrypto.getRandomValues.bind(webcrypto) });
    const user = userEvent.setup();
    const server = salesApi({ [payRoute]: ['no answer'] });
    open();
    const dialog = await record(user);
    await user.type(within(dialog).getByLabelText('Payment number'), 'HTTP-SYNTH');
    await user.click(within(dialog).getByRole('button', { name: 'Record payment' }));
    await within(dialog).findByRole('button', { name: 'Retry' });
    expect(server.to('POST', paymentsPath)).toHaveLength(1);
    expect(Object.keys(sessionStorage).some((k) => k.startsWith('erp.sales.payment.pending.v1.'))).toBe(true);
    expect(JSON.stringify(sessionStorage)).not.toContain('HTTP-SYNTH');
  });

  it('takes a payment of the whole balance, today, unless something else is typed', async () => {
    const user = userEvent.setup();
    let details = invoice;
    const server = salesApi({
      [invoiceRoute]: () => json(200, details),
      [paymentsRoute]: () =>
        json(200, page(details === invoice ? [] : [{ ...payment, amount: 1200, paidOn: '2026-12-22' }])),
      [payRoute]: () => {
        details = { ...invoice, paidAmount: 1200, balanceDue: 0 };
        return json(201, { payment: { ...payment, amount: 1200, paidOn: '2026-12-22' } });
      },
    });
    open();
    const dialog = await record(user);
    expect(within(dialog).getByLabelText('Amount')).toHaveValue('1200');
    await waitFor(() => expect(within(dialog).getByLabelText('Date')).toHaveValue('2026-12-22'));
    await user.type(within(dialog).getByLabelText('Payment number'), 'PAY-0008');
    await user.click(within(dialog).getByRole('button', { name: 'Record payment' }));

    expect(await screen.findByText('PAY-0008')).toBeInTheDocument();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Record payment' })).not.toBeInTheDocument(); // nothing is due
    expect(server.to('POST', paymentsPath)[0]!.body).toEqual({
      paymentNo: 'PAY-0008',
      paidOn: '2026-12-22',
      amount: 1200,
    });
  });

  it.each([
    ['1200.01', 'No more than what is due.'],
    ['0', 'More than 0.'],
    ['1.234', 'At most 2 decimals.'],
  ])('refuses an amount of %s, and days before the invoice or after today', async (amount, message) => {
    const user = userEvent.setup();
    const server = salesApi();
    open();
    const dialog = await record(user);
    const type = async (label: string, text: string) => {
      await user.clear(within(dialog).getByLabelText(label));
      await user.type(within(dialog).getByLabelText(label), text);
    };
    const send = () => user.click(within(dialog).getByRole('button', { name: 'Record payment' }));
    await type('Amount', amount);
    await type('Date', '2026-12-19');
    await send();
    expect(within(dialog).getByText(message)).toBeInTheDocument();
    expect(within(dialog).getByText('Not before Dec 20, 2026.')).toBeInTheDocument();
    expect(within(dialog).getByText('Fill this in.')).toBeInTheDocument();
    await type('Date', '2026-12-23');
    await send();
    expect(within(dialog).getByText('This day is still to come.')).toBeInTheDocument();
    expect(server.writes()).toEqual([]);
  });

  it('closes the open payment when someone else paid the rest meanwhile', async () => {
    const user = userEvent.setup();
    let details = invoice;
    const server = salesApi({ [invoiceRoute]: () => json(200, details) });
    open();
    await record(user);
    details = { ...invoice, paidAmount: 1200, balanceDue: 0 };
    reconnect();
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(server.writes()).toEqual([]);
  });

  it("can't send a payment while the invoice is being read again", async () => {
    const user = userEvent.setup();
    let reads = 0;
    const server = salesApi({ [invoiceRoute]: () => (++reads === 1 ? json(200, invoice) : 'never') });
    open();
    const dialog = await record(user);
    await user.type(within(dialog).getByLabelText('Payment number'), 'PAY-1');
    reconnect();
    await waitFor(() => expect(within(dialog).getByRole('button', { name: 'Record payment' })).toBeDisabled());
    await user.type(within(dialog).getByLabelText('Payment number'), '{Enter}');
    expect(server.writes()).toEqual([]);
  });

  it('keeps a payment without an answer for Retry after a reload, though nothing is due by then', async () => {
    const user = userEvent.setup();
    let details = invoice;
    const recorded = { ...payment, amount: 1200, paidOn: '2026-12-22' };
    const server = salesApi({
      [invoiceRoute]: () => json(200, details),
      [paymentsRoute]: () => json(200, page(details === invoice ? [] : [recorded])),
      [payRoute]: ['no answer', json(201, { payment: recorded })],
    });
    const { unmount } = open();
    const dialog = await record(user);
    await user.type(within(dialog).getByLabelText('Payment number'), 'PAY-0008');
    await user.click(within(dialog).getByRole('button', { name: 'Record payment' }));
    await within(dialog).findByRole('button', { name: 'Retry' });
    unmount();

    details = { ...invoice, paidAmount: 1200, balanceDue: 0 };
    open();
    const again = await screen.findByRole('dialog', { name: 'Payment for INV-0005' });
    expect(within(again).getByLabelText('Payment number')).toHaveValue('');
    expect(within(again).getByLabelText('Amount')).toHaveValue('');
    expect(JSON.stringify(sessionStorage)).not.toContain('PAY-0008');
    await user.type(within(again).getByLabelText('Payment number'), 'WRONG');
    await user.type(within(again).getByLabelText('Amount'), '1200');
    await user.type(within(again).getByLabelText('Date'), '2026-12-22');
    await user.click(within(again).getByRole('button', { name: 'Recover payment' }));
    await within(again).findByText(/These details do not match/);
    expect(server.to('POST', paymentsPath)).toHaveLength(1);
    await user.clear(within(again).getByLabelText('Payment number'));
    await user.type(within(again).getByLabelText('Payment number'), 'PAY-0008');
    await user.click(within(again).getByRole('button', { name: 'Recover payment' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    const [first, second] = server.to('POST', paymentsPath);
    expect(second!.body).toEqual(first!.body);
    expect(second!.headers.get('Idempotency-Key')).toBe(first!.headers.get('Idempotency-Key'));
  });

  it('unlocks after a definite original-key rejection rather than stranding the payment', async () => {
    const user = userEvent.setup();
    const server = salesApi({
      [payRoute]: ['no answer', problem(400, 'validation_error', 'Invalid original payment')],
    });
    open();
    const dialog = await record(user);
    await user.type(within(dialog).getByLabelText('Payment number'), 'PAY-INVALID');
    await user.click(within(dialog).getByRole('button', { name: 'Record payment' }));
    await user.click(await within(dialog).findByRole('button', { name: 'Retry' }));
    await within(dialog).findByText('Invalid original payment');
    expect(within(dialog).getByLabelText('Payment number')).toBeEnabled();
    expect(Object.keys(sessionStorage).some((k) => k.startsWith('erp.sales.payment.pending.v1.'))).toBe(false);
    expect(server.to('POST', paymentsPath)).toHaveLength(2);
  });

  it('retains opaque original-key recovery on idempotency conflict', async () => {
    const user = userEvent.setup();
    const server = salesApi({ [payRoute]: ['no answer', problem(409, 'idempotency_key_conflict', 'Conflicting key')] });
    open();
    const dialog = await record(user);
    await user.type(within(dialog).getByLabelText('Payment number'), 'PAY-CONFLICT');
    await user.click(within(dialog).getByRole('button', { name: 'Record payment' }));
    await user.click(await within(dialog).findByRole('button', { name: 'Retry' }));
    await within(dialog).findByText(/Do not start another payment/);
    expect(Object.keys(sessionStorage).some((k) => k.startsWith('erp.sales.payment.pending.v1.'))).toBe(true);
    expect(JSON.stringify(sessionStorage)).not.toContain('PAY-CONFLICT');
    expect(server.to('POST', paymentsPath)).toHaveLength(2);
  });

  it.each([
    [403, 'forbidden'],
    [400, 'error'],
    [418, 'unknown_response'],
  ])('retains first and retry opaque payment on ambiguous %i / %s', async (status, code) => {
    const user = userEvent.setup();
    const refusal = problem(status, code, 'Unresolved');
    const server = salesApi({ [payRoute]: [refusal, refusal] });
    open();
    const dialog = await record(user);
    await user.type(within(dialog).getByLabelText('Payment number'), 'PAY-AMBIGUOUS');
    await user.click(within(dialog).getByRole('button', { name: 'Record payment' }));
    await within(dialog).findByText(/Do not start another payment/);
    const key = Object.keys(sessionStorage).find((k) => k.startsWith('erp.sales.payment.pending.v1.'));
    expect(key).toBeDefined();
    expect(JSON.stringify(sessionStorage)).not.toContain('PAY-AMBIGUOUS');
    await user.click(await within(dialog).findByRole('button', { name: 'Retry' }));
    await waitFor(() => expect(server.to('POST', paymentsPath)).toHaveLength(2));
    await within(dialog).findByText(/Do not start another payment/);
    expect(sessionStorage.getItem(key!)).not.toBeNull();
    const [first, second] = server.to('POST', paymentsPath);
    expect(second!.headers.get('Idempotency-Key')).toBe(first!.headers.get('Idempotency-Key'));
  });

  it('takes back a payment once, with an entry of its own', async () => {
    const user = userEvent.setup();
    const refund = { ...payment, paymentId: 7, paymentNo: 'REF-7', paymentType: 'REFUND', paymentTypeLabel: 'Refund' };
    let rows = [payment, refund];
    const server = salesApi({
      [invoiceRoute]: () => json(200, partlyPaid),
      [paymentsRoute]: () => json(200, page(rows)),
      [takeBackRoute]: () => {
        rows = [
          { ...payment, paymentId: 9, paymentNo: 'PAY-0009', paidOn: '2026-12-22', reversesPaymentId: 8 as never },
          payment,
          refund,
        ];
        return json(201, { payment: rows[0] });
      },
    });
    open();
    await screen.findByText('REF-7');
    expect(screen.getAllByRole('button', { name: 'Take back' })).toHaveLength(1); // not for the refund
    await user.click(screen.getByRole('button', { name: 'Take back' }));
    const dialog = screen.getByRole('dialog', { name: 'Take back PAY-0008?' });
    expect(within(dialog).getByText(/₺500\.00 becomes due again/)).toBeInTheDocument();
    expect(within(dialog).queryByLabelText('Amount')).not.toBeInTheDocument();
    await user.type(within(dialog).getByLabelText('Payment number'), 'PAY-0009');
    await user.click(within(dialog).getByRole('button', { name: 'Take back' }));

    expect(await screen.findByText('Takes back PAY-0008')).toBeInTheDocument();
    expect(within(screen.getByText('PAY-0008').closest('tr')!).getByText('Taken back')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Take back' })).not.toBeInTheDocument();
    expect(server.to('POST', `${paymentsPath}/8/reverse`)[0]!.body).toEqual({
      paymentNo: 'PAY-0009',
      paidOn: '2026-12-22',
    });
  });

  it('shows a refusal in the dialog and reads the invoice again', async () => {
    const user = userEvent.setup();
    let details: typeof invoice = invoice;
    const replies: Reply[] = [problem(409, 'sales_payment_over_balance', 'The payment exceeds the balance due.')];
    salesApi({
      [invoiceRoute]: () => json(200, details),
      [payRoute]: () => {
        details = partlyPaid;
        return replies[0]!;
      },
    });
    open();
    const dialog = await record(user);
    await user.type(within(dialog).getByLabelText('Payment number'), 'PAY-0009');
    await user.click(within(dialog).getByRole('button', { name: 'Record payment' }));
    expect(await within(dialog).findByText('The payment exceeds the balance due.')).toBeInTheDocument();
    await waitFor(() => expect(within(dialog).getByLabelText('Amount')).toHaveValue('700'));
  });
});

describe('a refund', () => {
  // Paid in full on 21 December, then 3 of the 10 chairs came back on the 22nd.
  const note = {
    creditNoteId: 6,
    creditNoteNo: 'CN-0006',
    invoiceId: 5,
    issuedOn: '2026-12-22',
    reason: 'Scratched',
    subtotalAmount: 300,
    taxAmount: 60,
    currencyCode: 'TRY',
    returns: [],
  };
  const paid = { ...payment, amount: 1200 };
  const owed = { ...invoice, creditedAmount: 360, paidAmount: 1200, balanceDue: -360 };
  const open = (roles: Role[] = [Roles.Sales]) => renderApp('/sales/orders/12/invoices/5', roles);

  it('gives back all that is owed, not dated before the credit, and shows it', async () => {
    const user = userEvent.setup();
    let details = owed;
    const server = salesApi({
      [invoiceRoute]: () => json(200, details),
      [paymentsRoute]: () =>
        json(
          200,
          page(
            details === owed
              ? [paid]
              : [
                  {
                    ...paid,
                    paymentId: 10,
                    paymentNo: 'REF-1',
                    amount: 360,
                    paidOn: '2026-12-22',
                    paymentType: 'REFUND',
                    paymentTypeLabel: 'Refund',
                  },
                  paid,
                ],
          ),
        ),
      [creditNotesRoute]: () => json(200, page([note])),
      [refundRoute]: () => {
        details = { ...owed, refundedAmount: 360, balanceDue: 0 };
        return json(201, { ...paid, paymentId: 10, paymentNo: 'REF-1', amount: 360, paidOn: '2026-12-22' });
      },
    });
    open();
    const button = await screen.findByRole('button', { name: 'Record refund' });
    expect(screen.queryByRole('button', { name: 'Record payment' })).not.toBeInTheDocument();
    await waitFor(() => expect(button).toBeEnabled());
    await user.click(button);
    const dialog = screen.getByRole('dialog', { name: 'Refund for INV-0005' });
    const send = () => user.click(within(dialog).getByRole('button', { name: 'Record refund' }));
    const amount = within(dialog).getByLabelText('Amount');
    const day = within(dialog).getByLabelText('Date');
    expect(amount).toHaveValue('360');
    expect(amount).toHaveAccessibleDescription('₺360.00 is owed to the customer.');
    await user.type(within(dialog).getByLabelText('Payment number'), 'REF-1');
    await user.clear(amount);
    await user.type(amount, '360.01');
    await user.clear(day);
    await user.type(day, '2026-12-21');
    await send();
    expect(within(dialog).getByText('No more than what is owed to the customer.')).toBeInTheDocument();
    expect(within(dialog).getByText('Not before Dec 22, 2026.')).toBeInTheDocument();
    expect(server.writes()).toEqual([]);

    await user.clear(amount);
    await user.type(amount, '360');
    await user.clear(day);
    await user.type(day, '2026-12-22');
    await send();
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(server.to('POST', `${invoicesPath}/5/refunds`)[0]!.body).toEqual({
      paymentNo: 'REF-1',
      paidOn: '2026-12-22',
      amount: 360,
    });
    expect((await screen.findByText('Given back')).nextElementSibling).toHaveTextContent('₺360.00');
    expect(screen.queryByRole('button', { name: 'Record refund' })).not.toBeInTheDocument();
  });

  it('recovers a refund reversal opaquely and verifies its exact receipt and history', async () => {
    const user = userEvent.setup();
    const refund = {
      ...paid,
      paymentId: 7,
      paymentNo: 'REF-7',
      paymentType: 'REFUND',
      paymentTypeLabel: 'Refund',
      amount: 25,
    };
    const reversed = { ...refund, paymentId: 9, paymentNo: 'REF-R-9', paidOn: '2026-12-22', reversesPaymentId: 7 };
    let rows: (typeof refund | typeof reversed)[] = [refund, paid];
    let details = { ...owed, refundedAmount: 25, balanceDue: -335 };
    let attempts = 0;
    let detailReads = 0;
    const server = salesApi({
      [invoiceRoute]: () => json(200, details),
      [paymentsRoute]: () => json(200, page(rows)),
      ['GET /api/sales-orders/{orderId}/invoices/{invoiceId}/refunds/{refundId}']: () =>
        json(200, ++detailReads === 1 ? { ...reversed, reversesPaymentId: 8 } : reversed),
      ['POST /api/sales-orders/{orderId}/invoices/{invoiceId}/refunds/{refundId}/reverse']: () => {
        if (++attempts === 1) return 'no answer';
        details = { ...owed, refundedAmount: 0 };
        rows = [reversed, refund, paid];
        return json(201, reversed);
      },
    });
    const view = open();
    await user.click(await screen.findByRole('button', { name: 'Reverse refund' }));
    const dialog = screen.getByRole('dialog', { name: 'Reverse refund REF-7' });
    expect(within(dialog).queryByLabelText('Amount')).not.toBeInTheDocument();
    await user.type(within(dialog).getByLabelText('Payment number'), 'REF-R-9');
    await user.clear(within(dialog).getByLabelText('Date'));
    await user.type(within(dialog).getByLabelText('Date'), '2026-12-22');
    await user.click(within(dialog).getByRole('button', { name: 'Reverse refund' }));
    await within(dialog).findByRole('button', { name: 'Retry' });
    expect(server.to('POST', `${invoicesPath}/5/refunds/7/reverse`)[0]!.body).toEqual({
      paymentNo: 'REF-R-9',
      paidOn: '2026-12-22',
    });
    const opaqueKey = Object.keys(sessionStorage).find((key) => key.startsWith('erp.sales.payment.pending.v1.'))!;
    expect(JSON.parse(sessionStorage.getItem(opaqueKey)!)).toMatchObject({ kind: 'takeBackRefund', paymentId: 7 });
    expect(sessionStorage.getItem(opaqueKey)).not.toMatch(/REF-R-9|paidOn|amount/);
    view.unmount();
    open();
    const reopened = await screen.findByRole('dialog', { name: 'Reverse refund REF-7' });
    const number = within(reopened).getByLabelText('Payment number');
    expect(number).toHaveValue('');
    await user.type(number, 'WRONG');
    await user.type(within(reopened).getByLabelText('Date'), '2026-12-22');
    const recover = () => user.click(within(reopened).getByRole('button', { name: 'Recover payment' }));
    await recover();
    await within(reopened).findByText(/details do not match/);
    expect(attempts).toBe(1);
    await user.clear(number);
    await user.type(number, 'REF-R-9');
    await recover();
    const retry = await screen.findByRole('button', { name: 'Retry' });
    expect(attempts).toBe(2);
    expect(sessionStorage.getItem(opaqueKey)).not.toBeNull();
    await user.click(retry);
    expect(await screen.findByText('Reverses refund REF-7')).toBeInTheDocument();
    await waitFor(() => expect(sessionStorage.getItem(opaqueKey)).toBeNull());
    const writes = server.to('POST', `${invoicesPath}/5/refunds/7/reverse`);
    expect(writes).toHaveLength(3);
    expect(new Set(writes.map((one) => one.headers.get('Idempotency-Key'))).size).toBe(1);
    expect(detailReads).toBe(2);
  });

  it('is only shown to someone who may record it', async () => {
    salesApi({ [invoiceRoute]: () => json(200, owed), [paymentsRoute]: () => json(200, page([paid])) });
    open([Roles.Production]);
    expect((await screen.findByText('Credited')).nextElementSibling).toHaveTextContent('₺360.00');
    expect(screen.queryByRole('button', { name: 'Record refund' })).not.toBeInTheDocument();
  });
});

describe('Sales invoice corrections (SAL-15)', () => {
  const open = (role: Role = Roles.Sales) => renderApp('/sales/orders/12/invoices/5', [role]);
  const cancelRoute = 'POST /api/sales-orders/{orderId}/invoices/{invoiceId}/cancel';
  const reversalRoute = 'POST /api/sales-orders/{orderId}/invoices/{invoiceId}/credit-notes/{creditNoteId}/reversal';
  const fullyCredited = { ...invoice, creditedAmount: 1200, balanceDue: 0 };
  const original = {
    creditNoteId: 22,
    creditNoteNo: 'CN-22',
    invoiceId: 5,
    issuedOn: '2026-12-22',
    reason: 'Price correction',
    subtotalAmount: 1000,
    taxAmount: 200,
    currencyCode: 'TRY',
    returns: [],
    reversesCreditNoteId: null,
  };

  it('credits the exact remaining net and VAT through the form before cancellation', async () => {
    const issueRoute = 'POST /api/sales-orders/{orderId}/invoices/{invoiceId}/credit-notes';
    const previous = { ...original, subtotalAmount: 350, taxAmount: 70 };
    const added = { ...original, creditNoteId: 23, creditNoteNo: 'CN-BALANCE', subtotalAmount: 650, taxAmount: 130 };
    let current = { ...invoice, creditedAmount: 420, balanceDue: 780 };
    let notes = [previous];
    const server = salesApi({
      [invoiceRoute]: () => json(200, current),
      [creditNotesRoute]: () => json(200, page(notes)),
      [issueRoute]: () => {
        current = fullyCredited;
        notes = [added, previous];
        return json(201, { creditNote: added, creditedAmount: 1200, balanceDue: 0 });
      },
      [cancelRoute]: () => {
        current = { ...fullyCredited, status: 'CANCELLED', statusLabel: 'Cancelled' };
        return json(200, current);
      },
    });
    const user = userEvent.setup();
    open();
    await user.click(await screen.findByRole('button', { name: 'Credit remaining amount' }));
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByText('₺650.00')).toBeInTheDocument();
    expect(within(dialog).getByText('₺130.00')).toBeInTheDocument();
    expect(server.writes()).toHaveLength(0);
    await user.type(within(dialog).getByRole('textbox', { name: 'Credit note number' }), 'CN-BALANCE');
    await user.type(within(dialog).getByRole('textbox', { name: 'Reason' }), 'Invoice correction');
    await user.click(within(dialog).getByRole('button', { name: 'Credit remaining amount' }));
    expect(await screen.findByText('CN-BALANCE')).toBeInTheDocument();
    await user.click(await screen.findByRole('button', { name: 'Cancel invoice' }));
    await user.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Cancel invoice' }));
    expect(await screen.findByText('Cancelled')).toBeInTheDocument();
    expect(server.writes().map((x) => x.path)).toEqual([invoicesPath + '/5/credit-notes', invoicesPath + '/5/cancel']);
    expect(server.writes()[0]?.body).toEqual({
      creditNoteNo: 'CN-BALANCE',
      reason: 'Invoice correction',
      issuedOn: '2026-12-22',
      subtotalAmount: 650,
      taxAmount: 130,
    });
    expect(server.writes().every((x) => x.headers.get('Idempotency-Key'))).toBe(true);
  });

  it('confirms cancellation, sends an idempotency key and refreshes the old invoice status', async () => {
    let cancelled = false;
    const server = salesApi({
      [invoiceRoute]: () =>
        json(200, cancelled ? { ...fullyCredited, status: 'CANCELLED', statusLabel: 'Cancelled' } : fullyCredited),
      [cancelRoute]: () => {
        cancelled = true;
        return json(200, { ...fullyCredited, status: 'CANCELLED', statusLabel: 'Cancelled' });
      },
    });
    const user = userEvent.setup();
    open();
    await user.click(await screen.findByRole('button', { name: 'Cancel invoice' }));
    const dialog = await screen.findByRole('dialog');
    expect(server.writes()).toHaveLength(0);
    await user.click(within(dialog).getByRole('button', { name: 'Cancel invoice' }));
    expect(await screen.findByText('Cancelled')).toBeInTheDocument();
    const writes = server.writes();
    expect(writes).toHaveLength(1);
    expect(writes[0]?.path).toBe(invoicesPath + '/5/cancel');
    expect(writes[0]?.headers.get('Idempotency-Key')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Cancel invoice' })).not.toBeInTheDocument();
  });

  it.each([
    ['the user only reads', Roles.Production, fullyCredited],
    ['money was already paid', Roles.Sales, { ...fullyCredited, paidAmount: 10 }],
    ['the full amount was not credited', Roles.Sales, { ...fullyCredited, creditedAmount: 1199 }],
    [
      'a physical return is linked',
      Roles.Sales,
      { ...fullyCredited, lines: [{ ...fullyCredited.lines[0]!, returnedQuantity: 1 }] },
    ],
  ] as const)('does not offer cancellation when %s', async (_, role, detail) => {
    salesApi({ [invoiceRoute]: () => json(200, detail) });
    open(role);
    await screen.findByRole('heading', { name: detail.invoiceNo });
    expect(screen.queryByRole('button', { name: 'Cancel invoice' })).not.toBeInTheDocument();
  });

  it('reverses the original credit once, displays its history, and refreshes the amount due', async () => {
    let reversed = false;
    const reverse = {
      ...original,
      creditNoteId: 23,
      creditNoteNo: 'CN-23',
      reason: 'Wrong credit',
      reversesCreditNoteId: 22,
    };
    const server = salesApi({
      [invoiceRoute]: () => json(200, reversed ? invoice : fullyCredited),
      [creditNotesRoute]: () => json(200, page(reversed ? [reverse, original] : [original])),
      [reversalRoute]: () => {
        reversed = true;
        return json(201, { creditNote: reverse, creditedAmount: 0, balanceDue: 1200 });
      },
    });
    const user = userEvent.setup();
    open();
    await user.click(await screen.findByRole('button', { name: 'Reverse credit note' }));
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByRole('button', { name: 'Reverse credit note' })).toBeDisabled();
    await user.type(within(dialog).getByRole('textbox', { name: 'Reversal number' }), 'CN-23');
    await user.type(within(dialog).getByRole('textbox', { name: 'Reason' }), 'Wrong credit');
    await user.click(within(dialog).getByRole('button', { name: 'Reverse credit note' }));
    expect(await screen.findByText('Reverses CN-22')).toBeInTheDocument();
    expect(screen.getByText('Reversed')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Reverse credit note' })).not.toBeInTheDocument();
    expect(await screen.findByRole('button', { name: 'Record payment' })).toBeInTheDocument();
    const writes = server.writes();
    expect(writes).toHaveLength(1);
    expect(writes[0]?.path).toBe(invoicesPath + '/5/credit-notes/22/reversal');
    expect(writes[0]?.body).toEqual({ creditNoteNo: 'CN-23', reason: 'Wrong credit' });
    expect(writes[0]?.headers.get('Idempotency-Key')).toBeTruthy();
  });
});
