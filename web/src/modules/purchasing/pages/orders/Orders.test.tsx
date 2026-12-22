import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page, problem } from '@/test/fake-api';
import { renderApp } from '@/test/render';
import { masterData, order } from '../../test/data';

const related = {
  'GET /api/goods-receipts': () => json(200, page([])),
  'GET /api/supplier-invoices': () => json(200, page([])),
};

describe('the purchase order list', () => {
  it('shows the orders with their status label, and keeps the filters in the address', async () => {
    const user = userEvent.setup();
    const server = fakeApi({ ...masterData, 'GET /api/purchase-orders': () => json(200, page([order])) });
    const { router } = renderApp('/purchasing/orders', [Roles.Purchasing]);
    const row = (await screen.findByRole('link', { name: 'PO-2026-0006' })).closest('tr')!;
    expect(within(row).getByText('Sent to supplier')).toBeInTheDocument();

    await user.selectOptions(screen.getByLabelText('Status'), 'Approved');
    await waitFor(() => expect(router.state.location.search).toBe('?status=APPROVED'));
    await waitFor(() => expect(server.to('GET', '/api/purchase-orders').at(-1)!.query.get('status')).toBe('APPROVED'));
  });

  it('says when there are none', async () => {
    fakeApi({ ...masterData, 'GET /api/purchase-orders': () => json(200, page([])) });
    renderApp('/purchasing/orders', [Roles.Purchasing]);
    expect(await screen.findByText('No purchase orders yet.')).toBeInTheDocument();
  });
});

describe('one purchase order', () => {
  it('approves a draft after asking, and offers only what its status allows', async () => {
    const user = userEvent.setup();
    const draft = { ...order, status: 'DRAFT', statusLabel: 'Draft' };
    const server = fakeApi({
      ...masterData,
      ...related,
      'GET /api/purchase-orders/{id}': () => json(200, draft),
      'POST /api/purchase-orders/{id}/approve': () => json(200, { ...draft, status: 'APPROVED' }),
    });
    renderApp('/purchasing/orders/8', [Roles.Purchasing]);
    await screen.findByRole('heading', { name: 'Purchase order PO-2026-0006' });
    expect(screen.queryByRole('button', { name: 'Mark as sent' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Receive goods' })).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Approve' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Approve' }));
    await waitFor(() => expect(server.to('POST', '/api/purchase-orders/8/approve')).toHaveLength(1));
    expect(server.to('POST', '/api/purchase-orders/8/approve')[0]!.headers.get('Idempotency-Key')).toBeTruthy();
  });

  it("links a sent order to receiving goods, and hides every action from a role that can't write", async () => {
    fakeApi({ ...masterData, ...related, 'GET /api/purchase-orders/{id}': () => json(200, order) });
    const first = renderApp('/purchasing/orders/8', [Roles.Purchasing]);
    expect(await screen.findByRole('link', { name: 'Receive goods' })).toHaveAttribute(
      'href',
      '/purchasing/receipts/new?orderId=8',
    );
    first.unmount();

    renderApp('/purchasing/orders/8', [Roles.Production]);
    await screen.findByRole('heading', { name: 'Purchase order PO-2026-0006' });
    expect(screen.queryByRole('link', { name: 'Receive goods' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Close' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Cancel' })).not.toBeInTheDocument();
  });

  it('hides Cancel once goods were received, as the API refuses it', async () => {
    fakeApi({
      ...masterData,
      'GET /api/goods-receipts': () =>
        json(
          200,
          page([
            {
              receiptId: 6,
              receiptNo: 'GR-2026-0006',
              orderId: 8,
              orderNo: 'PO-2026-0006',
              locationId: 1,
              deliveryNoteNo: 'IRS-001',
              receivedOn: '2026-12-19',
            },
          ]),
        ),
      'GET /api/supplier-invoices': () => json(200, page([])),
      'GET /api/purchase-orders/{id}': () => json(200, order),
    });
    renderApp('/purchasing/orders/8', [Roles.Purchasing]);
    await screen.findByRole('link', { name: 'GR-2026-0006' });
    expect(screen.getByRole('button', { name: 'Close' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Cancel' })).not.toBeInTheDocument();
  });

  it.each([
    ['loading', () => 'never' as const],
    ['failed', () => problem(503, 'unavailable', 'The database is not available.')],
    [
      'only partly read',
      () =>
        json(
          200,
          page(
            [
              {
                invoiceId: 1,
                invoiceNo: 'FAT-1',
                orderId: 8,
                supplierId: 6,
                currencyCode: 'TRY',
                issuedOn: '2026-12-19',
                dueOn: '2027-01-18',
                totalAmount: 1,
                balanceDue: 0,
                status: 'CANCELLED',
                statusLabel: 'Cancelled',
              },
            ],
            201,
          ),
        ),
    ],
  ])('hides Cancel while the invoice lookup is %s', async (_, invoicesReply) => {
    fakeApi({
      ...masterData,
      'GET /api/goods-receipts': () => json(200, page([])),
      'GET /api/supplier-invoices': invoicesReply,
      'GET /api/purchase-orders/{id}': () => json(200, order),
    });
    renderApp('/purchasing/orders/8', [Roles.Purchasing]);
    await screen.findByRole('button', { name: 'Close' });
    // Give the lookup time to answer, then check again.
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(screen.queryByRole('button', { name: 'Cancel' })).not.toBeInTheDocument();
  });

  it('shows Cancel once both lookups prove there is nothing on the order', async () => {
    fakeApi({ ...masterData, ...related, 'GET /api/purchase-orders/{id}': () => json(200, order) });
    renderApp('/purchasing/orders/8', [Roles.Purchasing]);
    expect(await screen.findByRole('button', { name: 'Cancel' })).toBeInTheDocument();
  });
});
