import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page, problem } from '@/test/fake-api';
import { reconnect } from '@/test/reconnect';
import { renderApp } from '@/test/render';
import { held, invoice, masterData, supplier } from '../../test/data';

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

describe('changing the supplier of a new payment', () => {
  const suppliers = {
    ...masterData,
    'GET /api/suppliers': () =>
      json(200, page([supplier, { ...supplier, supplierId: 7, supplierCode: 'T-0007', supplierName: 'Kuzey Ahşap' }])),
  };
  const other = { ...approved, invoiceId: 9, invoiceNo: 'KA-009', supplierId: 7, balanceDue: 50 };
  const first = 'FAT-001, balance ₺172.80 (optional)';
  const second = 'KA-009, balance ₺50.00 (optional)';

  it("never offers the previous supplier's invoices while the new ones load", async () => {
    const user = userEvent.setup();
    const lookup = held();
    const server = fakeApi({
      ...suppliers,
      'GET /api/supplier-invoices': (call) =>
        call.query.get('supplierId') === '7' ? lookup.reply : json(200, page([approved])),
      'POST /api/supplier-payments': () => json(200, { paymentId: 5 }),
    });
    renderApp('/purchasing/payments/new', [Roles.Purchasing]);
    await screen.findByRole('option', { name: 'Doğu Metal' });
    await user.selectOptions(screen.getByLabelText('Supplier'), '6');
    await user.type(await screen.findByLabelText(first), '100');

    await user.selectOptions(screen.getByLabelText('Supplier'), '7');
    expect(await screen.findByText('Loading…')).toBeInTheDocument();
    expect(screen.queryByLabelText(first)).not.toBeInTheDocument();
    expect(screen.queryByText(/no approved invoice/)).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Record payment' })).toBeDisabled();
    await user.type(screen.getByLabelText('Amount'), '50{Enter}');
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();

    lookup.answer(json(200, page([other])));
    await user.type(await screen.findByLabelText(second), '50');
    await user.click(screen.getByRole('button', { name: 'Record payment' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Record payment' }));
    await waitFor(() => expect(server.writes()).toHaveLength(1));
    expect(server.writes()[0]!.body).toMatchObject({
      supplierId: 7,
      amount: 50,
      allocations: [{ invoiceId: 9, amount: 50 }],
    });
  });

  it("doesn't offer an invoice that isn't approved while switching from a refund back to a payment", async () => {
    const user = userEvent.setup();
    const lookup = held();
    let approvedReads = 0;
    fakeApi({
      ...suppliers,
      'GET /api/supplier-invoices': (call) => {
        if (call.query.get('status') !== 'APPROVED')
          return json(
            200,
            page([
              { ...invoice, invoiceNo: 'FAT-NEW' },
              { ...approved, balanceDue: -5 },
            ]),
          );
        approvedReads += 1;
        return approvedReads === 1 ? json(200, page([approved])) : lookup.reply;
      },
    });
    renderApp('/purchasing/payments/new', [Roles.Purchasing]);
    await screen.findByRole('option', { name: 'Kuzey Ahşap' });
    await user.selectOptions(screen.getByLabelText('Type'), 'REFUND');
    await user.selectOptions(screen.getByLabelText('Supplier'), '6');
    await screen.findByLabelText(/^FAT-001, balance -₺5\.00/);
    await user.type(screen.getByLabelText('Amount'), '5');
    approvedReads = 1; // the approved list is read from here on, and held back
    await user.selectOptions(screen.getByLabelText('Type'), 'PAYMENT');
    expect(await screen.findByText('Loading…')).toBeInTheDocument();
    expect(screen.queryByLabelText(/^FAT-NEW/)).not.toBeInTheDocument();
    expect(screen.getByLabelText('Amount')).toHaveValue('');
    expect(screen.getByRole('button', { name: 'Record payment' })).toBeDisabled();
  });

  it("can't be recorded while the invoices can't be read, and can after Retry", async () => {
    const user = userEvent.setup();
    let down = true;
    fakeApi({
      ...suppliers,
      'GET /api/supplier-invoices': () =>
        down ? problem(503, 'unavailable', 'The database is not available.') : json(200, page([approved])),
    });
    renderApp('/purchasing/payments/new', [Roles.Purchasing]);
    await screen.findByRole('option', { name: 'Doğu Metal' });
    await user.selectOptions(screen.getByLabelText('Supplier'), '6');
    const retry = await screen.findByRole('button', { name: 'Retry' });
    expect(screen.queryByText(/no approved invoice/)).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Record payment' })).toBeDisabled();
    down = false;
    await user.click(retry);
    await screen.findByLabelText(first);
    expect(screen.getByRole('button', { name: 'Record payment' })).toBeEnabled();
  });

  it("can't be confirmed once a newer read of the invoices fails", async () => {
    const user = userEvent.setup();
    let down = false;
    const server = fakeApi({
      ...suppliers,
      'GET /api/supplier-invoices/{id}': () => json(200, approved),
      'GET /api/supplier-invoices': () =>
        down ? problem(503, 'unavailable', 'The database is not available.') : json(200, page([approved])),
      'POST /api/supplier-payments': () => json(200, { paymentId: 5 }),
    });
    renderApp('/purchasing/payments/new?invoiceId=6', [Roles.Purchasing]);
    await screen.findByLabelText(first);
    await user.click(screen.getByRole('button', { name: 'Record payment' }));
    const dialog = within(screen.getByRole('dialog'));
    expect(dialog.getByRole('button', { name: 'Record payment' })).toBeEnabled();
    down = true;
    reconnect();
    await dialog.findByText(/invoices could not be loaded/);
    expect(dialog.getByRole('button', { name: 'Record payment' })).toBeDisabled();
    down = false;
    await user.click(dialog.getByRole('button', { name: 'Retry' }));
    await waitFor(() => expect(dialog.getByRole('button', { name: 'Record payment' })).toBeEnabled());
    await user.click(dialog.getByRole('button', { name: 'Record payment' }));
    await waitFor(() => expect(server.writes()).toHaveLength(1));
  });

  it('sends the same request with the same key on Retry after no answer', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...suppliers,
      'GET /api/supplier-invoices/{id}': () => json(200, approved),
      'GET /api/supplier-invoices': () => json(200, page([approved])),
      'POST /api/supplier-payments': ['no answer', json(200, { paymentId: 5 })],
    });
    renderApp('/purchasing/payments/new?invoiceId=6', [Roles.Purchasing]);
    await screen.findByLabelText(first);
    await user.click(screen.getByRole('button', { name: 'Record payment' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Record payment' }));
    const retry = await screen.findByRole('button', { name: 'Retry' });
    expect(screen.getByLabelText('Supplier')).toBeDisabled();
    await user.click(retry);
    await waitFor(() => expect(server.writes()).toHaveLength(2));
    const [sent, again] = server.writes();
    expect(again!.body).toEqual(sent!.body);
    expect(again!.headers.get('Idempotency-Key')).toBe(sent!.headers.get('Idempotency-Key'));
  });
});
