import { useQuery } from '@tanstack/react-query';
import { api, read } from '@/shared/api/client';

/** Query keys: a save reloads everything under `all`. */
export const itemKeys = {
  all: ['core', 'items'] as const,
  list: (query: ItemListQuery) => [...itemKeys.all, 'list', query] as const,
  one: (id: number) => [...itemKeys.all, 'one', id] as const,
};

export interface ItemListQuery {
  search?: string;
  categoryCode?: string;
  includeInactive: boolean;
  page: number;
  pageSize: number;
}

/** No placeholderData: under a new search or filter, the old rows would look like its answer. */
export function useItems(query: ItemListQuery) {
  return useQuery({
    queryKey: itemKeys.list(query),
    queryFn: ({ signal }) => read((signal) => api.GET('/api/items', { params: { query }, signal }), signal),
  });
}

export function useItem(id: number) {
  return useQuery({
    queryKey: itemKeys.one(id),
    queryFn: ({ signal }) => read((signal) => api.GET('/api/items/{id}', { params: { path: { id } }, signal }), signal),
  });
}

/** Item categories, in the user's language; only migrations change them. */
export function useCategories() {
  return useQuery({
    queryKey: ['core', 'item-categories'],
    queryFn: ({ signal }) => read((signal) => api.GET('/api/item-categories', { signal }), signal),
    staleTime: 30 * 60_000,
  });
}

/** Units of measure, in the user's language; only migrations change them. */
export function useUnits() {
  return useQuery({
    queryKey: ['core', 'units'],
    queryFn: ({ signal }) => read((signal) => api.GET('/api/units', { signal }), signal),
    staleTime: 30 * 60_000,
  });
}
