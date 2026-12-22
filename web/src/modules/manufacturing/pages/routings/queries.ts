import { useQuery } from '@tanstack/react-query';
import { readAllPages } from '@/shared/api/all-pages';
import { api, read } from '@/shared/api/client';
import type { RevisionStatus } from '../boms/values';

/** Query keys: a save reloads everything under `all`, the lists and the item's other revisions too. */
export const routingKeys = {
  all: ['manufacturing', 'routings'] as const,
  lists: () => [...routingKeys.all, 'list'] as const,
  list: (query: RoutingListQuery) => [...routingKeys.lists(), query] as const,
  one: (id: number) => [...routingKeys.all, 'one', id] as const,
};

export interface RoutingListQuery {
  itemId?: number;
  status?: RevisionStatus;
  page: number;
  pageSize: number;
}

/**
 * Routings by item code and revision. No previous page stays on screen while the next loads: after a filter changes,
 * the old rows would show under the new filter.
 */
export function useRoutings(query: RoutingListQuery) {
  return useQuery({
    queryKey: routingKeys.list(query),
    queryFn: ({ signal }) => read((signal) => api.GET('/api/routings', { params: { query }, signal }), signal),
  });
}

export function useRouting(id: number) {
  return useQuery({
    queryKey: routingKeys.one(id),
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/routings/{id}', { params: { path: { id } }, signal }), signal),
  });
}

/** Every revision of one item's routing, A first. */
export function useItemRoutings(itemId: number) {
  return useRoutings({ itemId, page: 1, pageSize: 200 });
}

/** Every active work centre, for a step. */
export function useActiveWorkCenters() {
  return useQuery({
    queryKey: ['manufacturing', 'work-centers', 'active'],
    queryFn: async ({ signal }) => ({
      items: await readAllPages((paging) =>
        read((signal) => api.GET('/api/work-centers', { params: { query: paging }, signal }), signal),
      ),
    }),
    staleTime: 5 * 60_000,
  });
}
