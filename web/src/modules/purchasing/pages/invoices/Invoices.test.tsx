import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page, problem } from '@/test/fake-api';
import { reconnect } from '@/test/reconnect';
import { renderApp } from '@/test/render';
import { held, invoice, masterData, match, receipt } from '../../test/data';

function invoiceApi(details: object, matched = true) {
  return {
    ...masterData,
    'GET /api/supplier-invoices/{id}': () => json(200, details),
    'GET /api/supplier-invoices/{id}/three-way-match': () => json(200, match(matched)),
    'GET /api/supplier-invoices/{id}/credit-notes': () => json(200, []),
    'GET /api/purchase-returns': () => json(200, page([])),
  };
}

describe('one supplier invoice', () => {
  it('shows the three-way match and the totals from the API', async () => {
    fakeApi(invoiceApi(invoice));
    renderApp('/purchasing/invoices/6', [Roles.Purchasing]);
    expect(await screen.findByText('Every line matches')).toBeInTheDocument();
    expect(screen.getAllByText('₺172.80').length).toBeGreaterThan(0);
    expect(screen.getByRole('button', { name: 'Approve' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Pay' })).not.toBeInTheDocument();
  });

  it('shows a line that differs', async () => {
    fakeApi(invoiceApi(invoice, false));
    renderApp('/purchasing/invoices/6', [Roles.Purchasing]);
    expect(await screen.findByText("Some lines don't match")).toBeInTheDocument();
    expect(screen.getByText('Differs')).toBeInTheDocument();
  });

  it("shows what credit notes take off the invoice's prices", async () => {
    const corrected = { ...match(true), priceCreditedAmount: 8, priceCreditedTax: 1.6 };
    fakeApi({ ...invoiceApi(invoice), 'GET /api/supplier-invoices/{id}/three-way-match': () => json(200, corrected) });
    renderApp('/purchasing/invoices/6', [Roles.Purchasing]);
    expect(
      await screen.findByText(/Credit notes take ₺8\.00 and ₺1\.60 VAT off this invoice's prices/),
    ).toBeInTheDocument();
  });

  it("offers paying an approved invoice with a balance, and nothing to a role that can't write", async () => {
    const approved = { ...invoice, status: 'APPROVED', statusLabel: 'Approved' };
    fakeApi(invoiceApi(approved));
    const first = renderApp('/purchasing/invoices/6', [Roles.Purchasing]);
    expect(await screen.findByRole('link', { name: 'Pay' })).toHaveAttribute(
      'href',
      '/purchasing/payments/new?invoiceId=6',
    );
    expect(screen.queryByRole('button', { name: 'Approve' })).not.toBeInTheDocument();
    first.unmount();

    renderApp('/purchasing/invoices/6', [Roles.HR]);
    await screen.findByText('Every line matches');
    expect(screen.queryByRole('link', { name: 'Pay' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Dispute' })).not.toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Record a credit note' })).not.toBeInTheDocument();
  });

  it('records a credit note that settles a return', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...invoiceApi(invoice),
      'GET /api/purchase-returns': () =>
        json(
          200,
          page([
            {
              returnId: 2,
              orderId: 8,
              receiptLineId: 7,
              itemId: 3,
              locationId: 1,
              quantity: 1,
              movementId: 31,
              reason: 'Wrong colour',
              creditNoteId: null,
            },
          ]),
        ),
      'POST /api/supplier-invoices/{id}/credit-notes': () => json(200, {}),
    });
    renderApp('/purchasing/invoices/6', [Roles.Purchasing]);
    await user.type(await screen.findByLabelText('Credit note'), 'ALC-01');
    await user.type(screen.getByLabelText(/^Reason/), 'Returned goods');
    await user.type(screen.getByLabelText('Subtotal'), '18');
    await user.type(screen.getByLabelText(/^VAT \(?optional/), '3,6');
    await user.click(await screen.findByLabelText(/^Settles return 2/));
    await user.click(screen.getByRole('button', { name: 'Record credit note' }));
    await waitFor(() => expect(server.writes()).toHaveLength(1));
    expect(server.writes()[0]!.body).toMatchObject({
      creditNoteNo: 'ALC-01',
      reason: 'Returned goods',
      subtotalAmount: 18,
      taxAmount: 3.6,
      returnIds: [2],
    });
  });
});

describe('cancelling an invoice', () => {
  it('is offered only while nothing was paid, credited or refunded', async () => {
    fakeApi(invoiceApi({ ...invoice, status: 'APPROVED', paidAmount: 10, balanceDue: 162.8 }));
    renderApp('/purchasing/invoices/6', [Roles.Purchasing]);
    await screen.findByRole('link', { name: 'Pay' });
    expect(screen.queryByRole('button', { name: 'Cancel' })).not.toBeInTheDocument();
  });
});

describe('recording an invoice', () => {
  it('bills what was accepted on the order and opens the new invoice', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...invoiceApi(invoice),
      'GET /api/purchase-orders': () =>
        json(200, page([{ orderId: 8, orderNo: 'PO-2026-0006', supplierName: 'Doğu Metal', status: 'SENT' }])),
      'GET /api/goods-receipts': () => json(200, page([{ receiptId: 6 }])),
      'GET /api/goods-receipts/{id}': () => json(200, receipt),
      'POST /api/supplier-invoices': () => json(200, invoice),
    });
    const { router } = renderApp('/purchasing/invoices/new?orderId=8', [Roles.Purchasing]);
    expect(await screen.findByText('GR-2026-0006, BL-0001: 8 left to bill')).toBeInTheDocument();
    await user.type(screen.getByLabelText('Invoice'), 'FAT-001');
    await user.type(screen.getByLabelText(/^Quantity/), '8');
    await user.click(screen.getByRole('button', { name: 'Record invoice' }));
    await waitFor(() => expect(router.state.location.pathname).toBe('/purchasing/invoices/6'));
    expect(server.to('POST', '/api/supplier-invoices')[0]!.body).toMatchObject({
      orderId: 8,
      invoiceNo: 'FAT-001',
      lines: [{ receiptLineId: 7, quantity: 8, unitPrice: null, taxRate: null }],
    });
  });

  it('refuses to record an invoice without any line', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...invoiceApi(invoice),
      'GET /api/purchase-orders': () =>
        json(200, page([{ orderId: 8, orderNo: 'PO-2026-0006', supplierName: 'Doğu Metal', status: 'SENT' }])),
      'GET /api/goods-receipts': () => json(200, page([{ receiptId: 6 }])),
      'GET /api/goods-receipts/{id}': () => json(200, receipt),
      'POST /api/supplier-invoices': () => json(200, invoice),
    });
    renderApp('/purchasing/invoices/new?orderId=8', [Roles.Purchasing]);
    await screen.findByText('GR-2026-0006, BL-0001: 8 left to bill');
    await user.type(screen.getByLabelText('Invoice'), 'FAT-001');
    await user.click(screen.getByRole('button', { name: 'Record invoice' }));
    expect(await screen.findByText(/at least one line/)).toBeInTheDocument();
    expect(server.writes()).toHaveLength(0);
  });
});

describe('changing the order of a new invoice', () => {
  const orders = [
    { orderId: 8, orderNo: 'PO-2026-0006', supplierName: 'Doğu Metal', status: 'SENT' },
    { orderId: 9, orderNo: 'PO-2026-0007', supplierName: 'Kuzey Ahşap', status: 'SENT' },
  ];
  const otherReceipt = {
    ...receipt,
    receiptId: 9,
    receiptNo: 'GR-2026-0009',
    orderId: 9,
    lines: [{ ...receipt.lines[0]!, receiptLineId: 12, itemCode: 'WD-0002', acceptedQuantity: 5 }],
  };
  const first = 'GR-2026-0006, BL-0001: 8 left to bill';
  const second = 'GR-2026-0009, WD-0002: 5 left to bill';

  it("never offers the previous order's receipt lines while the new ones load", async () => {
    const user = userEvent.setup();
    const lookup = held();
    const server = fakeApi({
      ...invoiceApi(invoice),
      'GET /api/purchase-orders': () => json(200, page(orders)),
      'GET /api/goods-receipts': (call) =>
        call.query.get('orderId') === '9' ? lookup.reply : json(200, page([{ receiptId: 6 }])),
      'GET /api/goods-receipts/{id}': (call) => json(200, call.path.endsWith('/9') ? otherReceipt : receipt),
      'POST /api/supplier-invoices': () => json(200, invoice),
    });
    renderApp('/purchasing/invoices/new?orderId=8', [Roles.Purchasing]);
    await screen.findByText(first);
    await user.type(screen.getByLabelText('Invoice'), 'FAT-002');
    await user.type(screen.getByLabelText(/^Quantity/), '8');

    await user.selectOptions(screen.getByLabelText('Purchase order'), '9');
    expect(await screen.findByText('Loading…')).toBeInTheDocument();
    expect(screen.queryByText(first)).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Record invoice' })).toBeDisabled();
    await user.type(screen.getByLabelText('Invoice'), '{Enter}');
    expect(server.writes()).toHaveLength(0);

    lookup.answer(json(200, page([{ receiptId: 9 }])));
    await screen.findByText(second);
    expect(screen.getByLabelText(/^Quantity/)).toHaveValue('');
    await user.type(screen.getByLabelText(/^Quantity/), '5');
    await user.click(screen.getByRole('button', { name: 'Record invoice' }));
    await waitFor(() => expect(server.writes()).toHaveLength(1));
    expect(server.writes()[0]!.body).toMatchObject({
      orderId: 9,
      invoiceNo: 'FAT-002',
      lines: [{ receiptLineId: 12, quantity: 5 }],
    });
  });

  it('forgets what was typed for an order once another is chosen', async () => {
    const user = userEvent.setup();
    fakeApi({
      ...invoiceApi(invoice),
      'GET /api/purchase-orders': () => json(200, page(orders)),
      'GET /api/goods-receipts': (call) => json(200, page([{ receiptId: call.query.get('orderId') === '9' ? 9 : 6 }])),
      'GET /api/goods-receipts/{id}': (call) => json(200, call.path.endsWith('/9') ? otherReceipt : receipt),
    });
    renderApp('/purchasing/invoices/new?orderId=8', [Roles.Purchasing]);
    await screen.findByText(first);
    await user.type(screen.getByLabelText(/^Quantity/), '8');
    await user.selectOptions(screen.getByLabelText('Purchase order'), '9');
    await screen.findByText(second);
    await user.selectOptions(screen.getByLabelText('Purchase order'), '8');
    await screen.findByText(first);
    expect(screen.getByLabelText(/^Quantity/)).toHaveValue('');
  });

  it("can't be recorded while the receipts can't be read, and can after Retry", async () => {
    const user = userEvent.setup();
    let down = true;
    const server = fakeApi({
      ...invoiceApi(invoice),
      'GET /api/purchase-orders': () => json(200, page(orders)),
      'GET /api/goods-receipts': () =>
        down ? problem(503, 'unavailable', 'The database is not available.') : json(200, page([{ receiptId: 6 }])),
      'GET /api/goods-receipts/{id}': () => json(200, receipt),
      'POST /api/supplier-invoices': () => json(200, invoice),
    });
    renderApp('/purchasing/invoices/new?orderId=8', [Roles.Purchasing]);
    const retry = await screen.findByRole('button', { name: 'Retry' });
    expect(screen.getByRole('button', { name: 'Record invoice' })).toBeDisabled();
    down = false;
    await user.click(retry);
    await screen.findByText(first);
    expect(screen.getByRole('button', { name: 'Record invoice' })).toBeEnabled();
    expect(server.writes()).toHaveLength(0);
  });

  it("can't be recorded once a newer read of the receipts fails, and keeps what was typed", async () => {
    const user = userEvent.setup();
    let down = false;
    fakeApi({
      ...invoiceApi(invoice),
      'GET /api/purchase-orders': () => json(200, page(orders)),
      'GET /api/goods-receipts': () =>
        down ? problem(503, 'unavailable', 'The database is not available.') : json(200, page([{ receiptId: 6 }])),
      'GET /api/goods-receipts/{id}': () => json(200, receipt),
    });
    renderApp('/purchasing/invoices/new?orderId=8', [Roles.Purchasing]);
    await screen.findByText(first);
    await user.type(screen.getByLabelText(/^Quantity/), '8');
    down = true;
    reconnect();
    expect(await screen.findByText(/receipts of this order could not be loaded/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Record invoice' })).toBeDisabled();
    down = false;
    await user.click(screen.getByRole('button', { name: 'Retry' }));
    await waitFor(() => expect(screen.getByRole('button', { name: 'Record invoice' })).toBeEnabled());
    expect(screen.getByLabelText(/^Quantity/)).toHaveValue('8');
  });

  it('sends the same request with the same key on Retry after no answer', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...invoiceApi(invoice),
      'GET /api/purchase-orders': () => json(200, page(orders)),
      'GET /api/goods-receipts': () => json(200, page([{ receiptId: 6 }])),
      'GET /api/goods-receipts/{id}': () => json(200, receipt),
      'POST /api/supplier-invoices': ['no answer', json(200, invoice)],
    });
    renderApp('/purchasing/invoices/new?orderId=8', [Roles.Purchasing]);
    await screen.findByText(first);
    await user.type(screen.getByLabelText('Invoice'), 'FAT-003');
    await user.type(screen.getByLabelText(/^Quantity/), '8');
    await user.click(screen.getByRole('button', { name: 'Record invoice' }));
    const retry = await screen.findByRole('button', { name: 'Retry' });
    expect(screen.getByLabelText('Purchase order')).toBeDisabled();
    await user.click(retry);
    await waitFor(() => expect(server.writes()).toHaveLength(2));
    const [sent, again] = server.writes();
    expect(again!.body).toEqual(sent!.body);
    expect(again!.headers.get('Idempotency-Key')).toBe(sent!.headers.get('Idempotency-Key'));
  });
});
