import { onlineManager } from '@tanstack/react-query';
import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { afterEach, expect, it } from 'vitest';
import { routes } from '@/app/routes';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page, problem } from '@/test/fake-api';
import { providers, signedIn, testQueryClient, testUser } from '@/test/render';
import { invoice, masterData, match, order, receipt } from './test/data';

const approved = { ...invoice, status: 'APPROVED', statusLabel: 'Approved' };
afterEach(() => onlineManager.setOnline(true));
function setup(path: string) {
  const qc = testQueryClient();
  const Provider = providers(signedIn(testUser([Roles.Purchasing])), qc);
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  const view = render(
    <Provider>
      <RouterProvider router={router} />
    </Provider>,
  );
  return { qc, ...view };
}
async function paused(qc: ReturnType<typeof testQueryClient>, ...key: string[]) {
  const queryKey = ['purchasing', ...key];
  act(() => {
    onlineManager.setOnline(false);
    void qc.invalidateQueries({ queryKey });
  });
  await waitFor(() =>
    expect(
      qc
        .getQueryCache()
        .findAll({ queryKey })
        .some((q) => q.state.status === 'success' && q.state.fetchStatus === 'paused'),
    ).toBe(true),
  );
}
it.each([['list'], ['one']])('blocks cached invoice submission while receipt %s reread is paused', async (kind) => {
  const user = userEvent.setup();
  const server = fakeApi({
    ...masterData,
    'GET /api/purchase-orders': () =>
      json(200, page([{ orderId: 8, orderNo: 'PO-2026-0006', supplierName: 'Doğu Metal', status: 'SENT' }])),
    'GET /api/goods-receipts': () => json(200, page([{ receiptId: 6 }])),
    'GET /api/goods-receipts/{id}': () => json(200, receipt),
    'POST /api/supplier-invoices': () => problem(409, 'invoice_quantity_exceeds_receipt', 'Quantity changed'),
  });
  const { qc, unmount } = setup('/purchasing/invoices/new?orderId=8');
  await screen.findByText('GR-2026-0006, BL-0001: 8 left to bill');
  await user.type(screen.getByLabelText('Invoice'), 'PAUSED-88');
  await user.type(screen.getByLabelText(/^Quantity/), '8');
  await paused(qc, 'receipts', kind);
  const button = screen.getByRole('button', { name: 'Record invoice' });
  await waitFor(() => expect(button).toBeDisabled());
  await user.click(button);
  await user.type(screen.getByLabelText('Invoice'), '{Enter}');
  expect(server.writes()).toHaveLength(0);
  unmount();
  qc.clear();
});

it('blocks an already-open payment confirmation offline and requires a new review after balance changes', async () => {
  const user = userEvent.setup();
  let current = approved;
  const server = fakeApi({
    ...masterData,
    'GET /api/supplier-invoices/{id}': () => json(200, current),
    'GET /api/supplier-invoices': () => json(200, page([current])),
    'POST /api/supplier-payments': () => problem(409, 'payment_exceeds_balance', 'Balance changed'),
  });
  const { qc, unmount } = setup('/purchasing/payments/new?invoiceId=6');
  await screen.findByLabelText('FAT-001, balance ₺172.80 (optional)');
  await user.click(screen.getByRole('button', { name: 'Record payment' }));
  const dialog = within(screen.getByRole('dialog'));
  await paused(qc, 'invoices');
  const button = dialog.getByRole('button', { name: 'Record payment' });
  await waitFor(() => expect(button).toBeDisabled());
  await user.click(button);
  expect(server.writes()).toHaveLength(0);
  current = { ...approved, balanceDue: 50 };
  act(() => onlineManager.setOnline(true));
  await screen.findByLabelText('FAT-001, balance ₺50.00 (optional)');
  expect(await dialog.findByText(/records changed/i)).toBeInTheDocument();
  expect(button).toBeDisabled();
  expect(server.writes()).toHaveLength(0);
  unmount();
  qc.clear();
});

it('closes an open Cancel order confirmation when the receipt or invoice evidence pauses', async () => {
  const user = userEvent.setup();
  const server = fakeApi({
    ...masterData,
    'GET /api/purchase-orders/{id}': () => json(200, order),
    'GET /api/goods-receipts': () => json(200, page([])),
    'GET /api/supplier-invoices': () => json(200, page([])),
    'POST /api/purchase-orders/{id}/cancel': () => problem(409, 'order_has_receipts', 'Changed'),
  });
  const { qc, unmount } = setup('/purchasing/orders/8');
  await user.click(await screen.findByRole('button', { name: 'Cancel' }));
  expect(screen.getByRole('dialog')).toBeInTheDocument();
  await paused(qc, 'receipts');
  await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
  expect(screen.queryByRole('button', { name: 'Cancel' })).not.toBeInTheDocument();
  expect(server.writes()).toHaveLength(0);
  unmount();
  qc.clear();
});

it('keeps an open receipt confirmation disabled while the order read is paused', async () => {
  const user = userEvent.setup();
  const server = fakeApi({
    ...masterData,
    'GET /api/purchase-orders': () => json(200, page([])),
    'GET /api/purchase-orders/{id}': () => json(200, order),
    'POST /api/purchase-orders/{orderId}/receipts': () => problem(409, 'receipt_exceeds_ordered', 'Changed'),
  });
  const { qc, unmount } = setup('/purchasing/receipts/new?orderId=8');
  await screen.findByRole('option', { name: 'DEPO-ANA – Main warehouse' });
  await user.selectOptions(screen.getByLabelText('Location'), '1');
  await user.type(screen.getByLabelText('Delivery note'), 'PAUSED-RECEIPT');
  await user.type(screen.getByLabelText('Accepted'), '2');
  await user.click(screen.getByRole('button', { name: 'Post goods receipt' }));
  const dialog = within(screen.getByRole('dialog'));
  await paused(qc, 'orders', 'one');
  const button = dialog.getByRole('button', { name: 'Post goods receipt' });
  await waitFor(() => expect(button).toBeDisabled());
  await user.click(button);
  expect(server.writes()).toHaveLength(0);
  unmount();
  qc.clear();
});

it('blocks a selected return while its lookup pauses and requires explicit review if it is no longer available', async () => {
  const user = userEvent.setup();
  let current = [
    {
      returnId: 2,
      orderId: 8,
      receiptLineId: 7,
      itemId: 3,
      locationId: 1,
      quantity: 1,
      movementId: 31,
      reason: 'Wrong colour',
      creditNoteId: null as number | null,
    },
  ];
  const server = fakeApi({
    ...masterData,
    'GET /api/supplier-invoices/{id}': () => json(200, invoice),
    'GET /api/supplier-invoices/{id}/three-way-match': () => json(200, match(true)),
    'GET /api/supplier-invoices/{id}/credit-notes': () => json(200, []),
    'GET /api/purchase-returns': () => json(200, page(current)),
    'POST /api/supplier-invoices/{id}/credit-notes': () => json(200, {}),
  });
  const { qc, unmount } = setup('/purchasing/invoices/6');
  await user.type(await screen.findByLabelText('Credit note'), 'PAUSED-CREDIT');
  await user.type(screen.getByLabelText(/^Reason/), 'Returned goods');
  await user.type(screen.getByLabelText('Subtotal'), '18');
  await user.click(await screen.findByLabelText(/^Settles return 2/));
  await paused(qc, 'returns');
  const button = screen.getByRole('button', { name: 'Record credit note' });
  await waitFor(() => expect(button).toBeDisabled());
  await user.click(button);
  expect(server.writes()).toHaveLength(0);
  current = [{ ...current[0]!, creditNoteId: 99 }];
  act(() => onlineManager.setOnline(true));
  const review = await screen.findByRole('button', { name: 'Review return selection' });
  expect(button).toBeDisabled();
  await user.click(review);
  expect(button).toBeEnabled();
  expect(server.writes()).toHaveLength(0);
  unmount();
  qc.clear();
});
