import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Roles } from '@/shared/roles';
import { fakeApi, json, problem } from '@/test/fake-api';
import { renderApp } from '@/test/render';

const route = '/sales/shipment-documents';
const request = '/api/sales-orders/2/shipment-documents/17';
const doc = {
  orderId: 2,
  documentId: 17,
  shipmentId: 39,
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
    expect(api.to('GET', request)).toHaveLength(1);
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
