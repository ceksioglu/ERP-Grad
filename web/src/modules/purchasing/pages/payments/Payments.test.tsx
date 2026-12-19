import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page } from '@/test/fake-api';
import { renderApp } from '@/test/render';
import { invoice, masterData } from '../../test/data';

const approved = { ...invoice, status: 'APPROVED', statusLabel: 'Approved' };

describe('paying an invoice', () => {
  it("starts from the invoice's balance, asks, and sends the allocation", async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...masterData,
      'GET /api/supplier-invoices/{id}': () => json(200, approved),
      'GET /api/supplier-invoices': () => json(200, page([approved])),
      'POST /api/supplier-payments': () => json(200, { paymentId: 5 }),
      'GET /api/supplier-payments/{id}': () => json(404, {}),
    });
    const { router } = renderApp('/purchasing/payments/new?invoiceId=6', [Roles.Purchasing]);
    expect(await screen.findByLabelText('FAT-001, balance ₺172.80 (optional)')).toHaveValue('172.8');
    expect(screen.getByLabelText('Amount')).toHaveValue('172.8');
    await user.click(screen.getByRole('button', { name: 'Record payment' }));
    expect(server.writes()).toHaveLength(0);
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Record payment' }));
    await waitFor(() => expect(router.state.location.pathname).toBe('/purchasing/payments/5'));
    expect(server.writes()[0]!.body).toMatchObject({
      supplierId: 6,
      paymentType: 'PAYMENT',
      paymentMethod: 'BANK_TRANSFER',
      currencyCode: 'TRY',
      amount: 172.8,
      allocations: [{ invoiceId: 6, amount: 172.8 }],
    });
  });

  it('lists payments and says when there are none', async () => {
    fakeApi({ ...masterData, 'GET /api/supplier-payments': () => json(200, page([])) });
    renderApp('/purchasing/payments', [Roles.Purchasing]);
    expect(await screen.findByText('No supplier payments yet.')).toBeInTheDocument();
  });
});
