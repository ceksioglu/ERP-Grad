import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { i18n } from '@/shared/i18n';
import { Roles } from '@/shared/roles';
import { fakeApi, json, problem } from '@/test/fake-api';
import { renderApp } from '@/test/render';
import { shipmentLabelPath } from './values';

const route = shipmentLabelPath(2, 17);
const request = '/api/sales-orders/2/shipment-documents/17';
const orderRequest = '/api/sales-orders/2';
const doc = {
  documentId: 17,
  orderId: 2,
  orderLineId: 4,
  shipmentNumber: 'SHP-00000017',
  shipmentId: null,
  isReversed: false,
  responsibleEmployeeId: 7,
  locationId: 6,
  preparedQuantity: 5,
};
const order = { orderId: 2, status: 'CONFIRMED', lines: [{ orderLineId: 4 }], orderNo: 'PRIVATE-ORDER' };
const print = () => screen.getByRole('button', { name: 'Print label' });
const sheet = () => document.querySelector('.shipment-label-sheet');

describe('prepared shipment label', () => {
  it('verifies both IDs, rechecks before printing, and isolates heading and number with no writes', async () => {
    const server = fakeApi({
      ['GET ' + request]: () => json(200, doc),
      ['GET ' + orderRequest]: () => json(200, order),
    });
    const invoke = vi.spyOn(window, 'print').mockImplementation(() => {
      expect(sheet()?.textContent).toBe('SHIPMENTSHP-00000017');
      expect(sheet()?.textContent).not.toContain('PRIVATE-ORDER');
    });
    renderApp(route, [Roles.Sales]);
    const preview = await screen.findByRole('region', { name: 'Shipment label preview' });
    expect(within(preview).getByText('SHP-00000017')).toBeInTheDocument();
    expect(sheet()).toBeNull(); // Browser menu print cannot use cached preview data.
    await userEvent.setup().click(print());
    await waitFor(() => expect(invoke).toHaveBeenCalledTimes(1));
    expect(server.to('GET', request)).toHaveLength(2);
    expect(server.to('GET', orderRequest)).toHaveLength(2);
    window.dispatchEvent(new Event('afterprint'));
    await waitFor(() => expect(sheet()).toBeNull());
    expect(server.writes()).toEqual([]);
  });
  it.each([
    ['wrong order', { ...doc, orderId: 9 }, order],
    ['wrong document', { ...doc, documentId: 18 }, order],
    ['wrong number', { ...doc, shipmentNumber: 'SHP-00000018' }, order],
    ['wrong line', { ...doc, orderLineId: 5 }, order],
    ['completed', { ...doc, shipmentId: 39 }, order],
    ['missing posting state', { ...doc, shipmentId: undefined }, order],
    ['missing reversal state', { ...doc, isReversed: undefined }, order],
    ['reversed', { ...doc, isReversed: true }, order],
    ['cancelled', doc, { ...order, status: 'CANCELLED' }],
  ])('never prints %s', async (_, d, o) => {
    const server = fakeApi({ ['GET ' + request]: () => json(200, d), ['GET ' + orderRequest]: () => json(200, o) });
    renderApp(route, [Roles.Admin]);
    await screen.findByText(/No printable label/);
    expect(sheet()).toBeNull();
    expect(screen.queryByRole('button', { name: 'Print label' })).not.toBeInTheDocument();
    expect(server.writes()).toEqual([]);
  });
  it('does not retain a label after a 404 on the print-time refresh', async () => {
    const server = fakeApi({
      ['GET ' + request]: [json(200, doc), problem(404, 'not_found', 'Missing document')],
      ['GET ' + orderRequest]: () => json(200, order),
    });
    const invoke = vi.spyOn(window, 'print').mockImplementation(() => {});
    renderApp(route, [Roles.Sales]);
    await screen.findByRole('region', { name: 'Shipment label preview' });
    await userEvent.setup().click(print());
    await screen.findByText('Missing document');
    expect(invoke).not.toHaveBeenCalled();
    expect(sheet()).toBeNull();
    expect(server.writes()).toEqual([]);
  });
  it('does not print a document completed during refresh', async () => {
    fakeApi({
      ['GET ' + request]: [json(200, doc), json(200, { ...doc, shipmentId: 39 })],
      ['GET ' + orderRequest]: () => json(200, order),
    });
    const invoke = vi.spyOn(window, 'print').mockImplementation(() => {});
    renderApp(route, [Roles.Sales]);
    await screen.findByRole('region', { name: 'Shipment label preview' });
    await userEvent.setup().click(print());
    await screen.findByText(/No printable label/);
    expect(invoke).not.toHaveBeenCalled();
    expect(sheet()).toBeNull();
  });
  it('does not query or offer the printing view to Production', async () => {
    const server = fakeApi({});
    renderApp(route, [Roles.Production]);
    await screen.findByRole('heading', { name: 'Numbered shipment lookup' });
    expect(server.to('GET', request)).toEqual([]);
    expect(sheet()).toBeNull();
  });
  it('keeps the verified numeric identity on the Turkish label', async () => {
    await i18n.changeLanguage('tr');
    const server = fakeApi({
      ['GET ' + request]: () => json(200, doc),
      ['GET ' + orderRequest]: () => json(200, order),
    });
    const invoke = vi.spyOn(window, 'print').mockImplementation(() => {
      expect(sheet()?.textContent).toBe('SEVKİYATSHP-00000017');
    });
    renderApp(route, [Roles.Admin]);
    await screen.findByRole('region', { name: 'Sevkiyat etiketi önizlemesi' });
    await userEvent.setup().click(screen.getByRole('button', { name: 'Etiketi yazdır' }));
    await waitFor(() => expect(invoke).toHaveBeenCalledTimes(1));
    expect(server.writes()).toEqual([]);
  });
});
