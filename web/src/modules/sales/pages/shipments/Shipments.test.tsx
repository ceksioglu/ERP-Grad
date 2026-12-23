import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Roles, type Role } from '@/shared/roles';
import { fakeApi, json, page, problem, type Call, type Reply } from '@/test/fake-api';
import { reconnect } from '@/test/reconnect';
import { renderApp } from '@/test/render';

// Shipping an order, with the API's answers faked. The API's rules (SAL-6 to SAL-8) have their own tests in
// tests/Erp.IntegrationTests/Sales. The signed-in test user is employee 7.

const chair = {
  itemId: 20,
  itemCode: 'MM-0002',
  itemName: 'Chair',
  unitLabel: 'pcs',
  isActive: true,
  isSellable: true,
};
const table = { ...chair, itemId: 30, itemCode: 'MM-0001', itemName: 'Table', isSerialized: true };
const line = (orderLineId: number, lineNo: number, itemId: number, left: number, more = {}) => ({
  orderLineId,
  orderId: 12,
  lineNo,
  itemId,
  quantity: 40,
  unitPrice: 100,
  taxRate: 20,
  progress: {
    orderedQuantity: 40,
    shippedQuantity: 40 - left,
    remainingToShipQuantity: left,
    availableToInvoiceQuantity: 0,
    canShip: left > 0,
    canInvoice: false,
    isSerialized: itemId === 30,
    shipmentDate: '2026-12-22',
    invoiceAsOfDate: '2026-12-22',
    ...more,
  },
});
const order = (lines = [line(71, 1, 20, 40)]) => ({
  orderId: 12,
  orderNo: 'SO-0012',
  customerId: 3,
  orderedOn: '2026-12-01',
  currencyCode: 'TRY',
  status: 'CONFIRMED',
  statusLabel: 'Confirmed',
  lines,
});
const prepared = {
  documentId: 5,
  shipmentNumber: 'SHP-00000005',
  orderId: 12,
  orderLineId: 71,
  locationId: 1,
  preparedQuantity: 10,
  createdBy: 7,
  responsibleEmployeeId: 7,
  shipmentId: null,
  actualQuantity: null,
  completedBy: null,
  completedOn: null,
};
const shipped = { ...prepared, shipmentId: 90, actualQuantity: 8, completedBy: 7, completedOn: '2026-12-22' };
const ayse = { employeeId: 7, employeeNo: 'E-0007', firstName: 'Ayşe', lastName: 'Demir', isActive: true };
const can = { employeeId: 8, employeeNo: 'E-0008', firstName: 'Can', lastName: 'Kaya', isActive: true };
const left = { employeeId: 9, employeeNo: 'E-0009', firstName: 'Old', lastName: 'Hand', isActive: false };

const documentsPath = '/api/sales-orders/12/shipment-documents';
function shippingApi(
  documents: ((call: Call) => Reply) | Reply[],
  more: Parameters<typeof fakeApi>[0] = {},
  details: unknown = order(),
) {
  return fakeApi({
    'GET /api/customers': () => json(200, page([{ customerId: 3, customerName: 'Deniz Mobilya', isActive: true }])),
    'GET /api/items': () => json(200, page([chair, table])),
    'GET /api/employees': () => json(200, page([ayse, can, left])),
    'GET /api/stock-locations': () =>
      json(
        200,
        page([
          { locationId: 1, locationCode: 'WH-01', locationName: 'Main', isActive: true },
          { locationId: 2, locationCode: 'WH-02', locationName: 'Closed', isActive: false },
        ]),
      ),
    'GET /api/stock/balances': () => json(200, page([{ locationId: 1, itemId: 20, quantity: 12 }])),
    'GET /api/sales-orders/{id}': () => json(200, details),
    'GET /api/sales-orders/{orderId}/shipment-documents': documents,
    ...more,
  });
}
const open = (roles: Role[] = [Roles.Sales]) => renderApp('/sales/orders/12', roles);
const section = () => screen.findByRole('region', { name: 'Shipments' });

describe("an order's shipments", () => {
  it('shows each one with what was prepared, what left, and who is responsible', async () => {
    shippingApi(() =>
      json(200, [shipped, { ...prepared, documentId: 6, shipmentNumber: 'SHP-00000006', responsibleEmployeeId: 9 }]),
    );
    open([Roles.Production]);

    const row = (await screen.findByText('SHP-00000005')).closest('tr')!;
    for (const text of ['1. MM-0002', 'WH-01', '10 pcs', '8 pcs', 'Ayşe Demir', 'Shipped Dec 22, 2026'])
      expect(await within(row).findByText(text)).toBeInTheDocument();
    const second = screen.getByText('SHP-00000006').closest('tr')!;
    expect(within(second).getByText('Prepared')).toBeInTheDocument();
    expect(within(second).getByText('Old Hand')).toBeInTheDocument(); // left the company, still named
    expect(within(second).queryByRole('link', { name: /Print shipment label/ })).not.toBeInTheDocument();
    // Production only reads.
    expect(within(await section()).queryByRole('button')).not.toBeInTheDocument();
  });

  it('makes the prepared shipment number itself the label link, leaving both row actions available', async () => {
    shippingApi(() => json(200, [prepared]));
    open([Roles.Sales]);
    const link = await screen.findByRole('link', { name: 'SHP-00000005: Print shipment label' });
    expect(link).toHaveTextContent(/^SHP-00000005$/);
    expect(link).toHaveAttribute('href', '/sales/orders/12/shipment-documents/5/label');
    const row = link.closest('tr')!;
    expect(within(row).getByRole('button', { name: 'Hand over' })).toBeEnabled();
    expect(within(row).getByRole('button', { name: 'Ship' })).toBeEnabled();
  });
  it.each([
    ['Reversed', { isReversed: true }],
    ['Shipped Dec 22, 2026', { isReversed: false }],
    ['Shipped Dec 22, 2026', {}], // an API without the field
  ])('shows a completed one as %s with %o, and offers nothing more to do with it', async (badge, more) => {
    shippingApi(() => json(200, [{ ...shipped, ...more }]));
    open([Roles.Sales, Roles.Admin]);

    const row = (await screen.findByText('SHP-00000005')).closest('tr')!;
    const status = within(row).getByText(badge);
    expect(status).toHaveClass('ui-badge', badge === 'Reversed' ? 'ui-badge--neutral' : 'ui-badge--success');
    // The number, what left and when stay, whatever happened to it later.
    expect(await within(row).findByText('8 pcs')).toBeInTheDocument();
    expect(row).toHaveTextContent('Shipped Dec 22, 2026');
    expect(within(row).queryByRole('button')).not.toBeInTheDocument();
    expect(within(row).queryByRole('link', { name: /Print shipment label/ })).not.toBeInTheDocument();
  });

  it('is not there for a draft', async () => {
    const server = shippingApi(() => json(200, []), {}, { ...order(), status: 'DRAFT', statusLabel: 'Draft' });
    open();
    expect(await screen.findByRole('heading', { name: 'SO-0012' })).toBeInTheDocument();
    expect(screen.queryByRole('region', { name: 'Shipments' })).not.toBeInTheDocument();
    expect(server.to('GET', documentsPath)).toEqual([]);
  });

  it('offers preparing one when only items with serial numbers are left', async () => {
    shippingApi(() => json(200, []), {}, order([line(71, 1, 20, 0), line(72, 2, 30, 4)]));
    open();
    expect(await screen.findByText('Nothing prepared or shipped yet.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Prepare shipment' })).toBeInTheDocument();
  });
});

describe('what an order allows', () => {
  const cancelled = {
    ...order([line(71, 1, 20, 40, { canShip: false }), line(72, 2, 30, 4)]),
    status: 'CANCELLED',
    statusLabel: 'Cancelled',
  };

  it('only shows the shipments of a cancelled order, to an Admin too', async () => {
    shippingApi(() => json(200, [prepared]), {}, cancelled);
    open([Roles.Admin]);
    expect(await screen.findByText('SHP-00000005')).toBeInTheDocument();
    expect(within(await section()).queryByRole('button')).not.toBeInTheDocument();
    expect(screen.queryByText(/Prepare a shipment, then/)).not.toBeInTheDocument();
  });

  it.each([
    ['Prepare shipment', 'Prepare a shipment'],
    ['Ship', 'Ship SHP-00000005?'],
    ['Hand over', 'Hand over SHP-00000005'],
  ])('closes the open "%s" dialog when the order is cancelled meanwhile', async (button, title) => {
    const user = userEvent.setup();
    let details: unknown = order();
    const server = shippingApi(() => json(200, [prepared]), {
      'GET /api/sales-orders/{id}': () => json(200, details),
    });
    open();
    await screen.findByText('SHP-00000005');
    await user.click(screen.getByRole('button', { name: button }));
    expect(screen.getByRole('dialog', { name: title })).toBeInTheDocument();

    details = cancelled;
    reconnect();
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(within(await section()).queryByRole('button')).not.toBeInTheDocument();
    expect(server.writes()).toEqual([]);
  });

  it('lets an order dated later be prepared, but not shipped before its day', async () => {
    shippingApi(
      () => json(200, [prepared]),
      {},
      {
        ...order([line(71, 1, 20, 40, { canShip: false })]),
        orderedOn: '2027-01-05',
      },
    );
    open();
    expect(await screen.findByRole('button', { name: 'Prepare shipment' })).toBeInTheDocument();
    expect(await screen.findByRole('button', { name: 'Hand over' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Ship' })).not.toBeInTheDocument();
    expect(
      within(await section()).getByText(/The order is dated Jan 5, 2027: shipments can be prepared now/),
    ).toBeInTheDocument();
  });
});

describe('preparing a shipment', () => {
  const prepare = async (user: ReturnType<typeof userEvent.setup>) => {
    const button = await screen.findByRole('button', { name: 'Prepare shipment' });
    await waitFor(() => expect(button).toBeEnabled());
    await user.click(button);
    return screen.findByRole('dialog', { name: 'Prepare a shipment' });
  };

  it('suggests what is left and not prepared yet, with yourself responsible, and adds it to the list', async () => {
    const user = userEvent.setup();
    const second = { ...prepared, documentId: 6, shipmentNumber: 'SHP-00000006', preparedQuantity: 30 };
    const server = shippingApi([json(200, [prepared]), json(200, [prepared, second])], {
      'POST /api/sales-orders/{orderId}/shipment-documents': () => json(201, second),
    });
    open();

    const dialog = await prepare(user);
    expect(await within(dialog).findByRole('option', { name: '1. MM-0002 – Chair' })).toBeInTheDocument();
    expect(within(dialog).getByLabelText('Quantity')).toHaveValue('30');
    expect(within(dialog).getByLabelText('Quantity')).toHaveAccessibleDescription(
      '40 pcs left to ship. 10 pcs of it is already in prepared shipments.',
    );
    await waitFor(() => expect(within(dialog).getByLabelText('Responsible')).toHaveValue('7'));
    expect(within(dialog).queryByRole('option', { name: /Old Hand/ })).not.toBeInTheDocument();
    expect(within(dialog).queryByRole('option', { name: /WH-02/ })).not.toBeInTheDocument();

    await user.click(within(dialog).getByRole('button', { name: 'Prepare shipment' }));
    expect(within(dialog).getByLabelText('From')).toHaveAccessibleDescription('Fill this in.');
    expect(server.writes()).toEqual([]);

    await user.selectOptions(within(dialog).getByLabelText('From'), 'WH-01 – Main · 12 pcs on hand');
    await user.click(within(dialog).getByRole('button', { name: 'Prepare shipment' }));
    expect(await screen.findByText('SHP-00000006')).toBeInTheDocument();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    const [post] = server.to('POST', documentsPath);
    expect(post!.body).toEqual({ orderLineId: 71, locationId: 1, responsibleEmployeeId: 7, quantity: 30 });
    expect(post!.headers.get('Idempotency-Key')).toBeTruthy();
  });

  it('keeps a refused one open with the reason, and reads the order again', async () => {
    const user = userEvent.setup();
    const server = shippingApi(() => json(200, []), {
      'POST /api/sales-orders/{orderId}/shipment-documents': () =>
        problem(
          409,
          'sales_shipment_assignee_ineligible',
          'Choose an active employee with an unlocked Sales or Admin account.',
        ),
    });
    open();
    const dialog = await prepare(user);
    await user.selectOptions(within(dialog).getByLabelText('From'), '1');
    await user.selectOptions(within(dialog).getByLabelText('Responsible'), '8');
    const before = server.to('GET', '/api/sales-orders/12').length;
    await user.click(within(dialog).getByRole('button', { name: 'Prepare shipment' }));

    expect(await within(dialog).findByText(/Choose an active employee with an unlocked/)).toBeInTheDocument();
    expect(within(dialog).getByLabelText('Responsible')).toHaveValue('8');
    await waitFor(() => expect(server.to('GET', '/api/sales-orders/12').length).toBeGreaterThan(before));
    await waitFor(() => expect(within(dialog).getByRole('button', { name: 'Prepare shipment' })).toBeEnabled());
  });

  it('asks for the line again when the chosen one has shipped meanwhile', async () => {
    const user = userEvent.setup();
    let details = order([line(71, 1, 20, 40), line(73, 3, 20, 5)]);
    const server = shippingApi(() => json(200, []), {
      'GET /api/sales-orders/{id}': () => json(200, details),
    });
    open();
    const dialog = await prepare(user);
    await user.selectOptions(within(dialog).getByLabelText('Order line'), '71');
    await user.selectOptions(within(dialog).getByLabelText('From'), '1');

    details = order([line(71, 1, 20, 0), line(73, 3, 20, 5)]);
    reconnect();
    await waitFor(() => expect(within(dialog).getByLabelText('Order line')).toHaveValue(''));
    await waitFor(() => expect(within(dialog).getByRole('button', { name: 'Prepare shipment' })).toBeEnabled());
    await user.click(within(dialog).getByRole('button', { name: 'Prepare shipment' }));
    expect(within(dialog).getByLabelText('Order line')).toHaveAccessibleDescription('Fill this in.');
    expect(server.writes()).toEqual([]);
  });

  it('comes back after a reload when no answer arrived, and sends the same request again', async () => {
    const user = userEvent.setup();
    const server = shippingApi(() => json(200, []), {
      'POST /api/sales-orders/{orderId}/shipment-documents': ['no answer', json(201, prepared)],
    });
    const { unmount } = open();
    const dialog = await prepare(user);
    await user.selectOptions(within(dialog).getByLabelText('From'), '1');
    await user.clear(within(dialog).getByLabelText('Quantity'));
    await user.type(within(dialog).getByLabelText('Quantity'), '4');
    await user.click(within(dialog).getByRole('button', { name: 'Prepare shipment' }));
    await within(dialog).findByRole('button', { name: 'Retry' });
    unmount();

    open();
    const again = await screen.findByRole('dialog', { name: 'Prepare a shipment' });
    expect(within(again).getByLabelText('Quantity')).toHaveValue('4');
    expect(within(again).getByRole('button', { name: 'Prepare shipment' })).toBeDisabled();
    await user.click(within(again).getByRole('button', { name: 'Retry' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    const [first, second] = server.to('POST', documentsPath);
    expect(second!.body).toEqual(first!.body);
    expect(second!.headers.get('Idempotency-Key')).toBe(first!.headers.get('Idempotency-Key'));
  });
});

describe('a prepared shipment', () => {
  it("is completed by the responsible person with what left, on the API's day", async () => {
    const user = userEvent.setup();
    const server = shippingApi([json(200, [prepared]), json(200, [shipped])], {
      'POST /api/sales-orders/{orderId}/shipment-documents/{documentId}/completion': () => json(200, shipped),
    });
    open();

    await user.click(await screen.findByRole('button', { name: 'Ship' }));
    const dialog = screen.getByRole('dialog', { name: 'Ship SHP-00000005?' });
    expect(
      await within(dialog).findByText('This takes MM-0002 – Chair out of stock at WH-01, dated Dec 22, 2026.'),
    ).toBeInTheDocument();
    const quantity = within(dialog).getByLabelText('Quantity');
    expect(quantity).toHaveValue('10');
    await waitFor(() => expect(quantity).toHaveAccessibleDescription(/WH-01 has 12 pcs now\.$/));
    await user.clear(quantity);
    await user.type(quantity, '11');
    await user.click(within(dialog).getByRole('button', { name: 'Ship' }));
    expect(quantity).toHaveAccessibleDescription(/No more than was prepared\.$/);
    expect(server.writes()).toEqual([]);

    await user.clear(quantity);
    await user.type(quantity, '8');
    await user.click(within(dialog).getByRole('button', { name: 'Ship' }));
    expect(await screen.findByText('Shipped Dec 22, 2026')).toBeInTheDocument();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(server.to('POST', `${documentsPath}/5/completion`)[0]!.body).toEqual({
      quantity: 8,
      shippedOn: '2026-12-22',
    });
  });

  it('offers completing only to who is responsible, and handing over only to its preparer or an Admin', async () => {
    const mine = { ...prepared, responsibleEmployeeId: 8 };
    shippingApi(() => json(200, [mine, { ...prepared, documentId: 6, shipmentNumber: 'SHP-00000006', createdBy: 8 }]));
    const { unmount } = open();
    const names = (number: string) =>
      within(screen.getByText(number).closest('tr')!)
        .queryAllByRole('button')
        .map((button) => button.textContent);
    await screen.findByText('SHP-00000005');
    expect(names('SHP-00000005')).toEqual(['Hand over']);
    expect(names('SHP-00000006')).toEqual(['Ship']);
    unmount();

    open([Roles.Admin]);
    await screen.findByText('SHP-00000006');
    expect(names('SHP-00000006')).toEqual(['Hand over', 'Ship']);
  });

  it('is handed over to someone else', async () => {
    const user = userEvent.setup();
    const handed = { ...prepared, responsibleEmployeeId: 8 };
    const server = shippingApi([json(200, [prepared]), json(200, [handed])], {
      'POST /api/sales-orders/{orderId}/shipment-documents/{documentId}/responsibility': () => json(200, handed),
    });
    open();

    await user.click(await screen.findByRole('button', { name: 'Hand over' }));
    const dialog = screen.getByRole('dialog', { name: 'Hand over SHP-00000005' });
    await within(dialog).findByRole('option', { name: 'E-0008 – Can Kaya' });
    expect(within(dialog).queryByRole('option', { name: /Ayşe/ })).not.toBeInTheDocument(); // has it already
    await user.selectOptions(within(dialog).getByLabelText('Responsible'), '8');
    await user.click(within(dialog).getByRole('button', { name: 'Hand over' }));

    expect(await screen.findByText('Can Kaya')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Ship' })).not.toBeInTheDocument();
    expect(server.to('POST', `${documentsPath}/5/responsibility`)[0]!.body).toEqual({ responsibleEmployeeId: 8 });
  });

  it('closes its dialog and shows why when someone else completed it meanwhile', async () => {
    const user = userEvent.setup();
    shippingApi([json(200, [prepared]), json(200, [shipped])], {
      'POST /api/sales-orders/{orderId}/shipment-documents/{documentId}/completion': () =>
        problem(409, 'sales_shipment_already_completed', 'This shipment document is already completed.'),
    });
    open();
    await user.click(await screen.findByRole('button', { name: 'Ship' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Ship' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(screen.getByText('This shipment document is already completed.')).toBeInTheDocument();
    expect(screen.getByText('Shipped Dec 22, 2026')).toBeInTheDocument();
  });

  it('closes its dialog when it is handed to someone else meanwhile, and keeps it closed when it comes back', async () => {
    const user = userEvent.setup();
    let responsibleEmployeeId = 7;
    const server = shippingApi(() => json(200, [{ ...prepared, responsibleEmployeeId }]));
    open();
    await user.click(await screen.findByRole('button', { name: 'Ship' }));
    expect(screen.getByRole('dialog', { name: 'Ship SHP-00000005?' })).toBeInTheDocument();

    responsibleEmployeeId = 8;
    reconnect();
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(screen.queryByRole('button', { name: 'Ship' })).not.toBeInTheDocument();

    responsibleEmployeeId = 7;
    reconnect();
    expect(await screen.findByRole('button', { name: 'Ship' })).toBeInTheDocument();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(server.writes()).toEqual([]);
  });

  it('sends the same request again on Retry, though it is someone else’s by then', async () => {
    const user = userEvent.setup();
    let responsibleEmployeeId = 7;
    const server = shippingApi(() => json(200, [{ ...prepared, responsibleEmployeeId }]), {
      'POST /api/sales-orders/{orderId}/shipment-documents/{documentId}/completion': [
        'no answer',
        problem(403, 'sales_shipment_responsible_only', 'Only the assigned employee can complete this shipment.'),
      ],
    });
    open();
    await user.click(await screen.findByRole('button', { name: 'Ship' }));
    const dialog = screen.getByRole('dialog', { name: 'Ship SHP-00000005?' });
    await user.clear(within(dialog).getByLabelText('Quantity'));
    await user.type(within(dialog).getByLabelText('Quantity'), '8');
    await user.click(within(dialog).getByRole('button', { name: 'Ship' }));
    await within(dialog).findByRole('button', { name: 'Retry' });

    responsibleEmployeeId = 8;
    reconnect();
    expect(await screen.findByText('Can Kaya')).toBeInTheDocument();
    expect(within(dialog).getByRole('button', { name: 'Ship' })).toBeDisabled();
    await user.click(within(dialog).getByRole('button', { name: 'Retry' }));

    // Refused for good: the dialog goes, and the reason stays on the page.
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(screen.getByText('Only the assigned employee can complete this shipment.')).toBeInTheDocument();
    const [first, second] = server.to('POST', `${documentsPath}/5/completion`);
    expect(first!.body).toEqual({ quantity: 8, shippedOn: '2026-12-22' });
    expect(second!.body).toEqual(first!.body);
    expect(second!.headers.get('Idempotency-Key')).toBe(first!.headers.get('Idempotency-Key'));
  });

  it("can't be sent from an open dialog while the shipments are being read again", async () => {
    const user = userEvent.setup();
    let answer: (reply: Reply) => void = () => {};
    let reads = 0;
    const server = shippingApi(() => json(200, []), {
      'GET /api/sales-orders/{orderId}/shipment-documents': () =>
        ++reads === 1 ? json(200, [prepared]) : new Promise<Reply>((resolve) => (answer = resolve)),
    });
    open();
    await user.click(await screen.findByRole('button', { name: 'Ship' }));
    const dialog = screen.getByRole('dialog', { name: 'Ship SHP-00000005?' });
    reconnect();
    await waitFor(() => expect(within(dialog).getByRole('button', { name: 'Ship' })).toBeDisabled());
    await user.type(within(dialog).getByLabelText('Quantity'), '{Enter}');
    expect(server.writes()).toEqual([]);
    answer(json(200, [shipped]));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
  });
});

describe('shipping items with serial numbers', () => {
  const completion = 'POST /api/sales-orders/{orderId}/shipment-documents/{documentId}/completion';
  const tables = { ...prepared, orderLineId: 72, preparedQuantity: 2 };
  const units = (...serials: string[]) =>
    json(200, page(serials.map((serialNumber, index) => ({ itemUnitId: index + 1, itemId: 30, serialNumber }))));

  function tablesApi(more: Parameters<typeof fakeApi>[0] = {}) {
    return shippingApi(
      () => json(200, [tables]),
      {
        'GET /api/stock/balances': () => json(200, page([{ locationId: 1, itemId: 30, quantity: 3 }])),
        'GET /api/item-units': () => units('T-1', 'T-2', 'T-3'),
        ...more,
      },
      order([line(72, 2, 30, 4)]),
    );
  }
  async function openShip(user: ReturnType<typeof userEvent.setup>) {
    await user.click(await screen.findByRole('button', { name: 'Ship' }));
    const dialog = screen.getByRole('dialog', { name: 'Ship SHP-00000005?' });
    return { dialog, ship: within(dialog).getByRole('button', { name: 'Ship' }) };
  }

  it('sends the ones that were ticked, and counts them as the quantity', async () => {
    const user = userEvent.setup();
    const server = tablesApi({ [completion]: () => json(200, { ...tables, shipmentId: 90 }) });
    open();
    const { dialog, ship } = await openShip(user);
    const group = await within(dialog).findByRole('group', { name: 'Serial numbers that leave' });
    expect(within(dialog).queryByLabelText('Quantity')).not.toBeInTheDocument();
    const read = server.to('GET', '/api/item-units')[0]!.query;
    expect([read.get('itemId'), read.get('locationId')]).toEqual(['30', '1']);

    await user.click(ship);
    expect(group).toHaveAccessibleDescription(/Choose the units that leave\.$/);
    for (const name of ['T-1', 'T-2', 'T-3']) await user.click(within(group).getByRole('checkbox', { name }));
    expect(within(dialog).queryByText('Choose the units that leave.')).not.toBeInTheDocument();
    await user.click(ship);
    expect(group).toHaveAccessibleDescription(/^3 chosen, 2 pcs prepared\..*No more than was prepared\.$/);
    expect(server.writes()).toEqual([]);

    await user.click(within(group).getByRole('checkbox', { name: 'T-2' }));
    await user.click(ship);
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(server.to('POST', `${documentsPath}/5/completion`)[0]!.body).toEqual({
      quantity: 2,
      shippedOn: '2026-12-22',
      serialNumbers: ['T-1', 'T-3'],
    });
  });

  it.each([
    ['units with serial numbers', 72, 30],
    ['other items', 71, 20],
  ])('lets no more %s leave than the order still needs, though more were prepared', async (_, orderLineId, itemId) => {
    const user = userEvent.setup();
    let left = 2;
    const server = tablesApi({
      'GET /api/sales-orders/{orderId}/shipment-documents': () => json(200, [{ ...tables, orderLineId }]),
      'GET /api/sales-orders/{id}': () => json(200, order([line(orderLineId, 1, itemId, left)])),
      [completion]: () => json(200, { ...tables, orderLineId, shipmentId: 90 }),
    });
    open();
    const { dialog, ship } = await openShip(user);
    const pick = async (name: string) => {
      if (itemId === 30) await user.click(await within(dialog).findByRole('checkbox', { name }));
    };
    await pick('T-1');
    await pick('T-2');
    left = 1; // another shipment of the line left meanwhile
    reconnect();
    await waitFor(() => expect(server.to('GET', '/api/sales-orders/12').length).toBeGreaterThan(1));
    await waitFor(() => expect(ship).toBeEnabled());
    await user.click(ship);
    expect(within(dialog).getByText(/only 1 pcs is left to ship on this line\.$/)).toBeInTheDocument();
    expect(server.writes()).toEqual([]);

    if (itemId === 30) await pick('T-2');
    else {
      await user.clear(within(dialog).getByLabelText('Quantity'));
      await user.type(within(dialog).getByLabelText('Quantity'), '1');
    }
    await user.click(ship);
    await waitFor(() => expect(server.writes()).toHaveLength(1));
    expect(server.writes()[0]!.body).toMatchObject({ quantity: 1 });
  });

  it('keeps one that left meanwhile in sight, and sends nothing until it is unticked', async () => {
    const user = userEvent.setup();
    let here = units('T-1', 'T-2');
    const server = tablesApi({
      'GET /api/item-units': () => here,
      [completion]: [
        problem(409, 'item_unit_not_in_stock', 'T-1 is not in stock.'),
        json(200, { ...tables, shipmentId: 90 }),
      ],
    });
    open();
    const { dialog, ship } = await openShip(user);
    await user.click(await within(dialog).findByRole('checkbox', { name: 'T-1' }));
    here = units('T-2');
    await user.click(ship);
    expect(await within(dialog).findByText('T-1 is not in stock.')).toBeInTheDocument();

    const gone = await within(dialog).findByRole('checkbox', { name: 'T-1 · not here any more' });
    await waitFor(() => expect(ship).toBeEnabled());
    await user.click(ship);
    expect(within(dialog).getByText('Not here any more: T-1. Untick what has left.')).toBeInTheDocument();
    expect(server.writes()).toHaveLength(1);

    await user.click(gone);
    await user.click(within(dialog).getByRole('checkbox', { name: 'T-2' }));
    await user.click(ship);
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(server.writes()[1]!.body).toMatchObject({ quantity: 1, serialNumbers: ['T-2'] });
  });

  it("can't be sent while the serial numbers are being read again", async () => {
    const user = userEvent.setup();
    let reads = 0;
    const server = tablesApi({ 'GET /api/item-units': () => (++reads === 1 ? units('T-1') : 'never') });
    open();
    const { dialog, ship } = await openShip(user);
    await user.click(await within(dialog).findByRole('checkbox', { name: 'T-1' }));
    expect(ship).toBeEnabled();

    reconnect();
    await waitFor(() => expect(reads).toBe(2));
    expect(ship).toBeDisabled();
    expect(server.writes()).toEqual([]);
  });

  it('comes back after a reload with what was ticked, and Retry sends the same request again', async () => {
    const user = userEvent.setup();
    let here = units('T-1', 'T-2');
    const server = tablesApi({
      'GET /api/item-units': () => here,
      [completion]: ['no answer', json(200, { ...tables, shipmentId: 90 })],
    });
    const { unmount } = open();
    const { dialog, ship } = await openShip(user);
    await user.click(await within(dialog).findByRole('checkbox', { name: 'T-2' }));
    await user.click(ship);
    await within(dialog).findByRole('button', { name: 'Retry' });
    unmount();

    here = units('T-1'); // it was saved, so T-2 has left
    open();
    const again = await screen.findByRole('dialog', { name: 'Ship SHP-00000005?' });
    expect(await within(again).findByRole('checkbox', { name: 'T-2' })).toBeChecked();
    await user.click(within(again).getByRole('button', { name: 'Retry' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    const [first, second] = server.to('POST', `${documentsPath}/5/completion`);
    expect(first!.body).toEqual({ quantity: 1, shippedOn: '2026-12-22', serialNumbers: ['T-2'] });
    expect(second!.body).toEqual(first!.body);
    expect(second!.headers.get('Idempotency-Key')).toBe(first!.headers.get('Idempotency-Key'));
  });

  it('says when some of the stock there has no recorded serial number', async () => {
    const user = userEvent.setup();
    tablesApi({ 'GET /api/item-units': () => units('T-1') });
    open();
    const { dialog } = await openShip(user);
    expect(await within(dialog).findByText(/Another 2 pcs can't ship yet/)).toBeInTheDocument();
  });
});

describe('reversing a shipment', () => {
  const reversal = 'POST /api/sales-orders/{orderId}/shipments/{shipmentId}/reversal';
  const out = (shippedQuantity: number, availableToInvoiceQuantity: number) =>
    order([line(71, 1, 20, 40 - shippedQuantity, { shippedQuantity, availableToInvoiceQuantity })]);
  const button = () => screen.queryByRole('button', { name: 'Reverse' });

  it('asks why, and shows it as reversed', async () => {
    const user = userEvent.setup();
    let isReversed = false;
    const server = shippingApi(
      () => json(200, [{ ...shipped, isReversed }]),
      {
        [reversal]: () => {
          isReversed = true;
          return json(200, {});
        },
      },
      out(8, 8),
    );
    open();
    await user.click(await screen.findByRole('button', { name: 'Reverse' }));
    const dialog = screen.getByRole('dialog', { name: 'Reverse SHP-00000005?' });
    expect(await within(dialog).findByText(/back in stock at WH-01/)).toBeInTheDocument();
    const send = within(dialog).getByRole('button', { name: 'Reverse' });
    await waitFor(() => expect(send).toBeEnabled());
    await user.click(send);
    expect(within(dialog).getByText('Fill this in.')).toBeInTheDocument();
    expect(server.writes()).toEqual([]);

    await user.type(within(dialog).getByLabelText('Reason'), 'Wrong address');
    await user.click(send);
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(server.to('POST', '/api/sales-orders/12/shipments/90/reversal')[0]!.body).toEqual({
      reason: 'Wrong address',
    });
    await waitFor(() => expect(button()).not.toBeInTheDocument()); // once is enough
  });

  it.each([
    ['some of its line is invoiced', [Roles.Sales], shipped, out(8, 5)],
    ['it was reversed already', [Roles.Sales], { ...shipped, isReversed: true }, out(8, 8)],
    ['it has not left yet', [Roles.Sales], prepared, out(8, 8)],
    ['the role only reads', [Roles.Production], shipped, out(8, 8)],
  ])('is not offered when %s', async (_, roles, document, details) => {
    shippingApi(() => json(200, [document]), {}, details);
    open(roles);
    expect(await within(await section()).findByText('SHP-00000005')).toBeInTheDocument();
    expect(button()).not.toBeInTheDocument();
  });

  it('keeps one without an answer for Retry after a reload', async () => {
    const user = userEvent.setup();
    let documents: object[] = [{ ...shipped, isReversed: false }];
    const server = shippingApi(() => json(200, documents), { [reversal]: ['no answer', json(200, {})] }, out(8, 8));
    const { unmount } = open();
    await user.click(await screen.findByRole('button', { name: 'Reverse' }));
    const dialog = screen.getByRole('dialog');
    await user.type(within(dialog).getByLabelText('Reason'), 'Wrong address{Enter}');
    await within(dialog).findByRole('button', { name: 'Retry' });
    unmount();
    documents = [{ ...shipped, isReversed: true }]; // it was saved after all
    open();
    const again = await screen.findByRole('dialog', { name: 'Reverse SHP-00000005?' });
    expect(within(again).getByLabelText('Reason')).toHaveValue('Wrong address');
    await user.click(within(again).getByRole('button', { name: 'Retry' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    const [first, second] = server.writes();
    expect(second!.headers.get('Idempotency-Key')).toBe(first!.headers.get('Idempotency-Key'));
  });
});
