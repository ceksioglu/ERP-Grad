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
    // Production only reads.
    expect(within(await section()).queryByRole('button')).not.toBeInTheDocument();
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
  });

  it('is not there for a draft', async () => {
    const server = shippingApi(() => json(200, []), {}, { ...order(), status: 'DRAFT', statusLabel: 'Draft' });
    open();
    expect(await screen.findByRole('heading', { name: 'SO-0012' })).toBeInTheDocument();
    expect(screen.queryByRole('region', { name: 'Shipments' })).not.toBeInTheDocument();
    expect(server.to('GET', documentsPath)).toEqual([]);
  });

  it('says that items with serial numbers cannot ship yet, and offers nothing when only they are left', async () => {
    shippingApi(() => json(200, []), {}, order([line(71, 1, 20, 0), line(72, 2, 30, 4)]));
    open();
    expect(
      within(await section()).getByText(/Items with serial numbers can't be shipped here yet\./),
    ).toBeInTheDocument();
    expect(await screen.findByText('Nothing prepared or shipped yet.')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Prepare shipment' })).not.toBeInTheDocument();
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
    expect(screen.queryByText(/Prepare a shipment, then|Items with serial numbers/)).not.toBeInTheDocument();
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
