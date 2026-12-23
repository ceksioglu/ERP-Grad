import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { i18n } from '@/shared/i18n';
import { Roles } from '@/shared/roles';
import { fakeApi, json, problem } from '@/test/fake-api';
import { renderApp } from '@/test/render';

const route = '/sales/shipment-documents';
const request = '/api/sales-orders/2/shipment-documents/17';
const doc = {
  orderId: 2,
  documentId: 17,
  shipmentId: 39,
  isReversed: false,
  shipmentNumber: 'SH-2026-0099',
  responsibleEmployeeId: 7,
  orderLineId: 4,
  locationId: 6,
  preparedQuantity: 5,
  actualQuantity: 4,
  completedOn: '2026-12-17',
};

describe('numbered shipment lookup', () => {
  it('looks up both IDs with GET and renders the document separately from the posted shipment', async () => {
    const api = fakeApi({ ['GET ' + request]: () => json(200, doc) });
    renderApp(route, [Roles.Sales]);
    const user = userEvent.setup();
    await user.type(screen.getByRole('textbox', { name: /order id/i }), '2');
    await user.type(screen.getByRole('textbox', { name: /document id/i }), '17');
    await user.click(screen.getByRole('button', { name: /find document/i }));
    await screen.findByRole('heading', { name: doc.shipmentNumber });
    expect(screen.getByText('17')).toBeInTheDocument();
    expect(screen.getByText('39')).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Print shipment label' })).not.toBeInTheDocument();
    expect(api.to('GET', request)).toHaveLength(1);
    expect(api.writes()).toEqual([]);
  });

  it('shows a prepared document without posting history', async () => {
    const api = fakeApi({
      ['GET ' + request]: () => json(200, { ...doc, shipmentId: null, actualQuantity: null, completedOn: null }),
    });
    renderApp(route + '?orderId=2&documentId=17', [Roles.Sales]);
    expect(await screen.findByText('Prepared')).toBeInTheDocument();
    expect(screen.getByText('Not yet posted')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Print shipment label' })).toHaveAttribute(
      'href',
      '/sales/orders/2/shipment-documents/17/label',
    );
    expect(screen.queryByText('Actual quantity')).not.toBeInTheDocument();
    expect(screen.queryByText('Completion date')).not.toBeInTheDocument();
    expect(api.writes()).toEqual([]);
  });

  it('shows Reversed instead of Completed after refreshing, without changing posting history', async () => {
    const api = fakeApi({ ['GET ' + request]: [json(200, doc), json(200, { ...doc, isReversed: true })] });
    renderApp(route + '?orderId=2&documentId=17', [Roles.Sales]);
    expect(await screen.findByText('Completed')).toBeInTheDocument();
    await userEvent.setup().click(screen.getByRole('button', { name: 'Refresh document' }));
    expect(await screen.findByText('Reversed')).toBeInTheDocument();
    expect(screen.queryByText('Completed')).not.toBeInTheDocument();
    expect(screen.getByRole('heading', { name: doc.shipmentNumber })).toBeInTheDocument();
    for (const [label, value] of [
      ['Posted shipment ID', '39'],
      ['Prepared quantity', '5'],
      ['Actual quantity', '4'],
      ['Completion date', 'Dec 17, 2026'],
    ]) {
      expect(screen.getByText(label).nextElementSibling).toHaveTextContent(value!);
    }
    expect(api.to('GET', request)).toHaveLength(2);
    expect(api.writes()).toEqual([]);
  });

  it('shows the Turkish reversal label on the read-only lookup', async () => {
    await i18n.changeLanguage('tr');
    const api = fakeApi({ ['GET ' + request]: () => json(200, { ...doc, isReversed: true }) });
    renderApp(route + '?orderId=2&documentId=17', [Roles.Production]);
    expect(await screen.findByText('Geri alındı')).toBeInTheDocument();
    expect(screen.queryByText('Tamamlandı')).not.toBeInTheDocument();
    expect(api.writes()).toEqual([]);
  });

  it('does not show an out-of-scope response', async () => {
    const api = fakeApi({ ['GET ' + request]: () => json(200, { ...doc, orderId: 9 }) });
    renderApp(route + '?orderId=2&documentId=17', [Roles.Sales]);
    await waitFor(() => expect(api.to('GET', request)).toHaveLength(1));
    await screen.findByRole('status');
    expect(screen.queryByRole('heading', { name: doc.shipmentNumber })).not.toBeInTheDocument();
    expect(api.writes()).toEqual([]);
  });

  it('handles a document that does not belong to the requested order', async () => {
    const api = fakeApi({ ['GET ' + request]: () => problem(404, 'not_found', 'Not found') });
    renderApp(route + '?orderId=2&documentId=17', [Roles.Sales]);
    await waitFor(() => expect(api.to('GET', request)).toHaveLength(1));
    await screen.findByRole('status');
    expect(screen.queryByRole('heading', { name: doc.shipmentNumber })).not.toBeInTheDocument();
    expect(api.writes()).toEqual([]);
  });
});
