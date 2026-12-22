import { useQuery } from '@tanstack/react-query';
import { readAllPages } from '@/shared/api/all-pages';
import { api, read } from '@/shared/api/client';
import type { RevisionStatus } from './values';

/** Query keys: a save reloads everything under `all`, the lists and the item's other revisions too. */
export const bomKeys = {
  all: ['manufacturing', 'boms'] as const,
  lists: () => [...bomKeys.all, 'list'] as const,
  list: (query: BomListQuery) => [...bomKeys.lists(), query] as const,
  one: (id: number) => [...bomKeys.all, 'one', id] as const,
};

export interface BomListQuery {
  itemId?: number;
  status?: RevisionStatus;
  effectiveOn?: string;
  page: number;
  pageSize: number;
}

/**
 * BOMs by item code and revision. No previous page stays on screen while the next loads: after a filter changes, the
 * old rows would show under the new filter.
 */
export function useBoms(query: BomListQuery) {
  return useQuery({
    queryKey: bomKeys.list(query),
    queryFn: ({ signal }) => read((signal) => api.GET('/api/boms', { params: { query }, signal }), signal),
  });
}

export function useBom(id: number) {
  return useQuery({
    queryKey: bomKeys.one(id),
    queryFn: ({ signal }) => read((signal) => api.GET('/api/boms/{id}', { params: { path: { id } }, signal }), signal),
  });
}

/** Every revision of one item's BOM, A first (an item has a handful, far fewer than 200). */
export function useItemBoms(itemId: number) {
  return useBoms({ itemId, page: 1, pageSize: 200 });
}

/**
 * Every active item, for a BOM line's component: the form keeps the consumable ones (MFG-1), and the API still checks
 * the component.
 */
export function useActiveItems() {
  return useQuery({
    queryKey: ['core', 'items', 'active'],
    queryFn: async ({ signal }) => ({
      items: await readAllPages((paging) =>
        read((signal) => api.GET('/api/items', { params: { query: paging }, signal }), signal),
      ),
    }),
    staleTime: 5 * 60_000,
  });
}
