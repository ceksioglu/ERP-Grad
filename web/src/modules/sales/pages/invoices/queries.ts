import { useQuery } from '@tanstack/react-query';
import { readAllPages } from '@/shared/api/all-pages';
import { api, read } from '@/shared/api/client';
import { orderKeys } from '../orders/queries';

/** Under the order's key: an invoice or a payment changes what the order still has to invoice, so all reload together. */
export const invoiceKeys = {
  all: (orderId: number) => [...orderKeys.one(orderId), 'invoices'] as const,
  one: (orderId: number, invoiceId: number) => [...invoiceKeys.all(orderId), invoiceId] as const,
};

/** An order's invoices, the newest first. */
export function useInvoices(orderId: number) {
  return useQuery({
    queryKey: invoiceKeys.all(orderId),
    queryFn: ({ signal }) =>
      readAllPages((query) =>
        read(
          (signal) => api.GET('/api/sales-orders/{orderId}/invoices', { params: { path: { orderId }, query }, signal }),
          signal,
        ),
      ),
  });
}

export function useInvoice(orderId: number, invoiceId: number) {
  return useQuery({
    queryKey: invoiceKeys.one(orderId, invoiceId),
    queryFn: ({ signal }) =>
      read(
        (signal) =>
          api.GET('/api/sales-orders/{orderId}/invoices/{invoiceId}', {
            params: { path: { orderId, invoiceId } },
            signal,
          }),
        signal,
      ),
  });
}

/** An invoice's payments, and the ones that took one back, the newest first. */
export function usePayments(orderId: number, invoiceId: number) {
  return useQuery({
    queryKey: [...invoiceKeys.one(orderId, invoiceId), 'payments'] as const,
    queryFn: ({ signal }) =>
      readAllPages((query) =>
        read(
          (signal) =>
            api.GET('/api/sales-orders/{orderId}/invoices/{invoiceId}/payments', {
              params: { path: { orderId, invoiceId }, query },
              signal,
            }),
          signal,
        ),
      ),
  });
}
