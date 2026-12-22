import { useQuery } from '@tanstack/react-query';
import { api, read } from '@/shared/api/client';

/** Query keys: a save reloads everything under `all`. */
export const supplierKeys = {
  all: ['core', 'suppliers'] as const,
  list: (query: SupplierListQuery) => [...supplierKeys.all, 'list', query] as const,
  one: (id: number) => [...supplierKeys.all, 'one', id] as const,
};

export interface SupplierListQuery {
  search?: string;
  includeInactive: boolean;
  page: number;
  pageSize: number;
}

/** No placeholderData: under a new search or filter, the old rows would look like its answer. */
export function useSuppliers(query: SupplierListQuery) {
  return useQuery({
    queryKey: supplierKeys.list(query),
    queryFn: ({ signal }) => read((signal) => api.GET('/api/suppliers', { params: { query }, signal }), signal),
  });
}

export function useSupplier(id: number) {
  return useQuery({
    queryKey: supplierKeys.one(id),
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/suppliers/{id}', { params: { path: { id } }, signal }), signal),
  });
}
