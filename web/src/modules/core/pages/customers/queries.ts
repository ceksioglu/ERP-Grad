import { useQuery } from '@tanstack/react-query';
import { api, read } from '@/shared/api/client';

/** Query keys: a save reloads everything under `all`. */
export const customerKeys = {
  all: ['core', 'customers'] as const,
  list: (query: CustomerListQuery) => [...customerKeys.all, 'list', query] as const,
  one: (id: number) => [...customerKeys.all, 'one', id] as const,
};

export interface CustomerListQuery {
  search?: string;
  includeInactive: boolean;
  page: number;
  pageSize: number;
}

/** No placeholderData: under a new search or filter, the old rows would look like its answer. */
export function useCustomers(query: CustomerListQuery) {
  return useQuery({
    queryKey: customerKeys.list(query),
    queryFn: ({ signal }) => read((signal) => api.GET('/api/customers', { params: { query }, signal }), signal),
  });
}

export function useCustomer(id: number) {
  return useQuery({
    queryKey: customerKeys.one(id),
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/customers/{id}', { params: { path: { id } }, signal }), signal),
  });
}
