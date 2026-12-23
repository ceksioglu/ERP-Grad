import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api, read } from '@/shared/api/client';

/** Query keys: a save reloads what it changed. */
export const orderKeys = {
  all: ['sales', 'orders'] as const,
  lists: () => [...orderKeys.all, 'list'] as const,
  list: (query: OrderListQuery) => [...orderKeys.lists(), query] as const,
  one: (id: number) => [...orderKeys.all, 'one', id] as const,
};

export interface OrderListQuery {
  page: number;
  pageSize: number;
}

/** Orders, the last entered first. The API has no filters for them yet. */
export function useOrders(query: OrderListQuery) {
  return useQuery({
    queryKey: orderKeys.list(query),
    queryFn: ({ signal }) => read((signal) => api.GET('/api/sales-orders', { params: { query }, signal }), signal),
    placeholderData: keepPreviousData,
  });
}

export function useOrder(id: number) {
  return useQuery({
    queryKey: orderKeys.one(id),
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/sales-orders/{id}', { params: { path: { id } }, signal }), signal),
  });
}

/** Explicitly refreshed before asking and again before sending a cancellation. It is advisory, never a lock. */
export function useOrderCancellationEligibility(id: number) {
  return useQuery({
    queryKey: [...orderKeys.one(id), 'cancellation-eligibility'],
    queryFn: ({ signal }) =>
      read(
        (signal) => api.GET('/api/sales-orders/{id}/cancellation-eligibility', { params: { path: { id } }, signal }),
        signal,
      ),
    enabled: false,
    retry: false,
  });
}

const minutes = 60_000;

/** Every customer, retired ones too, so old orders show their names (200 is more than the company has). */
export function useCustomers() {
  return useQuery({
    queryKey: ['core', 'customers', 'with-retired'],
    queryFn: ({ signal }) =>
      read(
        (signal) => api.GET('/api/customers', { params: { query: { includeInactive: true, pageSize: 200 } }, signal }),
        signal,
      ),
    staleTime: 5 * minutes,
  });
}

/** One customer: from the list above, or read alone when it isn't there. Orders carry only the customer's ID. */
export function useCustomer(id: number) {
  const all = useCustomers();
  const listed = all.data?.items.find((customer) => customer.customerId === id);
  const one = useQuery({
    queryKey: ['core', 'customers', 'one', id],
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/customers/{id}', { params: { path: { id } }, signal }), signal),
    enabled: !all.isPending && !listed,
    staleTime: 5 * minutes,
  });
  return listed ?? one.data;
}

/** Every item, retired ones too, so old orders show their names (200 is more than the company has). */
export function useItems() {
  return useQuery({
    queryKey: ['core', 'items', 'with-retired'],
    queryFn: ({ signal }) =>
      read(
        (signal) => api.GET('/api/items', { params: { query: { includeInactive: true, pageSize: 200 } }, signal }),
        signal,
      ),
    staleTime: 5 * minutes,
  });
}

/** One item: from the list above, or read alone when it isn't there. Order lines carry only the item's ID. */
export function useItem(id: number) {
  const all = useItems();
  const listed = all.data?.items.find((item) => item.itemId === id);
  const one = useQuery({
    queryKey: ['core', 'items', 'one', id],
    queryFn: ({ signal }) => read((signal) => api.GET('/api/items/{id}', { params: { path: { id } }, signal }), signal),
    enabled: !all.isPending && !listed,
    staleTime: 5 * minutes,
  });
  return listed ?? one.data;
}
