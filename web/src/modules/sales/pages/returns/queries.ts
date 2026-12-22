import { queryOptions, useQuery } from '@tanstack/react-query';
import { readAllPages } from '@/shared/api/all-pages';
import { api, read } from '@/shared/api/client';
import { orderKeys } from '../orders/queries';
import { stockKey } from '../shipments/queries';

/** An invoice's credit notes with the goods each brought back, the newest first. Reloading the order reloads them. */
export function useCreditNotes(orderId: number, invoiceId: number) {
  return useQuery({
    queryKey: [...orderKeys.one(orderId), 'invoices', invoiceId, 'credit-notes'] as const,
    queryFn: ({ signal }) =>
      readAllPages((query) =>
        read(
          (signal) =>
            api.GET('/api/sales-orders/{orderId}/invoices/{invoiceId}/credit-notes', {
              params: { path: { orderId, invoiceId }, query },
              signal,
            }),
          signal,
        ),
      ),
  });
}

/** The units shipped on an order line that the customer still has: the ones that can come back. */
export const unitsWithCustomer = (orderLineId: number) =>
  queryOptions({
    queryKey: [...stockKey, 'with-customer', orderLineId] as const,
    queryFn: ({ signal }) =>
      readAllPages((paging) =>
        read((signal) => api.GET('/api/item-units', { params: { query: { ...paging, orderLineId } }, signal }), signal),
      ),
  });

/** The units one return brought back. A return can't be changed, so neither can these. */
export function useReturnedUnits(returnId: number) {
  return useQuery({
    queryKey: ['sales', 'returned-units', returnId] as const,
    queryFn: ({ signal }) =>
      readAllPages((paging) =>
        read((signal) => api.GET('/api/item-units', { params: { query: { ...paging, returnId } }, signal }), signal),
      ),
    staleTime: Infinity,
  });
}
