import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page, problem } from '@/test/fake-api';
import { renderApp } from '@/test/render';
import { masterData, order, receipt } from '../../test/data';

const summary = {
  receiptId: 6,
  receiptNo: 'GR-2026-0006',
  orderId: 8,
  orderNo: 'PO-2026-0006',
  locationId: 1,
  deliveryNoteNo: 'IRS-001',
  receivedOn: '2026-12-19',
};

describe('the goods receipt list', () => {
  it('shows each receipt with its ID', async () => {
    fakeApi({
      ...masterData,
      'GET /api/goods-receipts': () => json(200, page([summary])),
      'GET /api/purchase-orders': () => json(200, page([])),
    });
    renderApp('/purchasing/receipts', [Roles.Purchasing]);
    const row = (await screen.findByRole('link', { name: 'GR-2026-0006' })).closest('tr')!;
    expect(within(row).getByText('6')).toBeInTheDocument();
    expect(within(row).getByText('IRS-001')).toBeInTheDocument();
    expect(within(row).getByText('DEPO-ANA')).toBeInTheDocument();
  });

  it('says when there are none, and shows the API error when it fails', async () => {
    fakeApi({
      ...masterData,
      'GET /api/goods-receipts': () => json(200, page([])),
      'GET /api/purchase-orders': () => json(200, page([])),
    });
    const first = renderApp('/purchasing/receipts', [Roles.Purchasing]);
    expect(await screen.findByText('No goods received yet.')).toBeInTheDocument();
    first.unmount();

    fakeApi({
      ...masterData,
      'GET /api/goods-receipts': () => problem(503, 'unavailable', 'The database is not available.'),
      'GET /api/purchase-orders': () => json(200, page([])),
    });
    renderApp('/purchasing/receipts', [Roles.Purchasing]);
    expect(await screen.findByText('The database is not available.')).toBeInTheDocument();
  });

  it('hides "Receive goods" from a role that can\'t write', async () => {
    fakeApi({
      ...masterData,
      'GET /api/goods-receipts': () => json(200, page([summary])),
      'GET /api/purchase-orders': () => json(200, page([])),
    });
    renderApp('/purchasing/receipts', [Roles.Sales]);
    await screen.findByRole('link', { name: 'GR-2026-0006' });
    expect(screen.queryByRole('link', { name: 'Receive goods' })).not.toBeInTheDocument();
  });
});

describe('receiving goods', () => {
  it('posts what passed and failed inspection, after asking, and opens the new receipt with its ID', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...masterData,
      'GET /api/purchase-orders': (call) =>
        json(200, page(call.query.get('status') === 'SENT' ? [{ ...order, lines: undefined }] : [])),
      'GET /api/purchase-orders/{id}': () => json(200, order),
      'POST /api/purchase-orders/{orderId}/receipts': () => json(200, receipt),
      'GET /api/goods-receipts/{id}': () => json(200, receipt),
    });
    const { router } = renderApp('/purchasing/receipts/new?orderId=8', [Roles.Purchasing]);

    await screen.findByRole('option', { name: 'DEPO-ANA – Main warehouse' });
    await user.selectOptions(screen.getByLabelText('Location'), 'DEPO-ANA – Main warehouse');
    await user.type(screen.getByLabelText('Delivery note'), 'IRS-001');
    await user.type(screen.getByLabelText('Accepted'), '8');
    await user.type(screen.getByLabelText(/^Rejected/), '2');
    await user.click(screen.getByRole('button', { name: 'Post goods receipt' }));
    // A rejection needs its reason before anything is sent.
    expect(await screen.findByText('Say why goods were rejected.')).toBeInTheDocument();
    await user.type(screen.getByLabelText(/^Rejection reason/), 'Scratched surface');
    await user.click(screen.getByRole('button', { name: 'Post goods receipt' }));
    expect(server.writes()).toHaveLength(0);
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Post goods receipt' }));

    await waitFor(() => expect(router.state.location.pathname).toBe('/purchasing/receipts/6'));
    const post = server.to('POST', '/api/purchase-orders/8/receipts')[0]!;
    expect(post.headers.get('Idempotency-Key')).toBeTruthy();
    expect(post.body).toMatchObject({
      locationId: 1,
      deliveryNoteNo: 'IRS-001',
      lines: [{ orderLineId: 11, acceptedQuantity: 8, rejectedQuantity: 2, rejectionReason: 'Scratched surface' }],
    });
    expect(await screen.findByRole('heading', { name: 'Receipt ID 6 · GR-2026-0006' })).toBeInTheDocument();
    expect(
      screen.getByText('psql -v from= -v to= -v receipt_id=6 -f database/reports/p2p/goods-receipts.sql'),
    ).toBeInTheDocument();
  });

  it("shows the API's refusal and sends nothing more", async () => {
    const user = userEvent.setup();
    fakeApi({
      ...masterData,
      'GET /api/purchase-orders': () => json(200, page([])),
      'GET /api/purchase-orders/{id}': () => json(200, order),
      'POST /api/purchase-orders/{orderId}/receipts': () =>
        problem(409, 'receipt_exceeds_ordered', 'More than is still open on the order.'),
    });
    renderApp('/purchasing/receipts/new?orderId=8', [Roles.Purchasing]);
    await screen.findByRole('option', { name: 'DEPO-ANA – Main warehouse' });
    await user.selectOptions(screen.getByLabelText('Location'), 'DEPO-ANA – Main warehouse');
    await user.type(screen.getByLabelText('Delivery note'), 'IRS-001');
    await user.type(screen.getByLabelText('Accepted'), '80');
    await user.click(screen.getByRole('button', { name: 'Post goods receipt' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Post goods receipt' }));
    expect(await screen.findByText('More than is still open on the order.')).toBeInTheDocument();
    expect(screen.getByLabelText('Accepted')).toBeEnabled();
  });
});
