import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page } from '@/test/fake-api';
import { renderApp } from '@/test/render';
import { invoice, masterData, match, receipt } from '../../test/data';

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
