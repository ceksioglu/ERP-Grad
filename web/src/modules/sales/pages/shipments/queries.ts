import { useQuery } from '@tanstack/react-query';
import { readAllPages } from '@/shared/api/all-pages';
import { api, read } from '@/shared/api/client';
import { orderKeys } from '../orders/queries';
import type { ShipmentDocument } from './values';

/** Shipping moves stock, so it reloads what the stock screens show too: they keep everything under this key. */
export const stockKey = ['inventory', 'stock'] as const;

/** An order's shipments, the first prepared first. Under the order's key: reloading the order reloads them. */
export function useShipments(orderId: number) {
  return useQuery({
    queryKey: [...orderKeys.one(orderId), 'shipments'] as const,
    queryFn: async ({ signal }) => {
      const params = { path: { orderId } };
      const rows = await read(
        (signal) => api.GET('/api/sales-orders/{orderId}/shipment-documents', { params, signal }),
        signal,
      );
      return rows as ShipmentDocument[];
    },
  });
}

const minutes = 60_000;

/** Every employee, those who left too, so old shipments show their names. */
export function useEmployees() {
  return useQuery({
    queryKey: ['core', 'employees', 'every-page'],
    queryFn: ({ signal }) =>
      readAllPages((paging) =>
        read(
          (signal) => api.GET('/api/employees', { params: { query: { ...paging, includeInactive: true } }, signal }),
          signal,
        ),
      ),
    staleTime: 5 * minutes,
  });
}

/** Every stock location, retired ones too, so old shipments show where they left from. */
export function useLocations() {
  return useQuery({
    queryKey: ['inventory', 'locations', 'every-page'],
    queryFn: ({ signal }) =>
      readAllPages((paging) =>
        read(
          (signal) =>
            api.GET('/api/stock-locations', { params: { query: { ...paging, includeInactive: true } }, signal }),
          signal,
        ),
      ),
    staleTime: 5 * minutes,
  });
}

/** What each location holds of one item now. Waits until the item is known. */
export function useItemStock(itemId: number | undefined) {
  return useQuery({
    queryKey: [...stockKey, 'to-ship', itemId] as const,
    queryFn: ({ signal }) =>
      readAllPages((paging) =>
        read((signal) => api.GET('/api/stock/balances', { params: { query: { ...paging, itemId } }, signal }), signal),
      ),
    enabled: itemId !== undefined,
    select: (rows) => new Map(rows.map((row) => [row.locationId, row.quantity])),
  });
}

/** The units of a serial-numbered item at one location, which can leave from there. Not read without an item. */
export function useUnitsAt(itemId: number | undefined, locationId: number) {
  return useQuery({
    queryKey: [...stockKey, 'to-ship', itemId, 'units', locationId] as const,
    queryFn: ({ signal }) =>
      readAllPages((paging) =>
        read(
          (signal) => api.GET('/api/item-units', { params: { query: { ...paging, itemId, locationId } }, signal }),
          signal,
        ),
      ),
    enabled: itemId !== undefined,
  });
}
