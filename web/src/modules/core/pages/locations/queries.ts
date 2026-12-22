import { useQuery } from '@tanstack/react-query';
import { api, read } from '@/shared/api/client';

/** Query keys: a save reloads everything under `all`, the location pickers of other screens too. */
export const locationKeys = {
  all: ['inventory', 'locations'] as const,
  list: (query: LocationListQuery) => [...locationKeys.all, 'list', query] as const,
  one: (id: number) => [...locationKeys.all, 'one', id] as const,
};

export interface LocationListQuery {
  includeInactive: boolean;
  page: number;
  pageSize: number;
}

/** No placeholderData: under a new filter, the old rows would look like its answer. */
export function useLocations(query: LocationListQuery) {
  return useQuery({
    queryKey: locationKeys.list(query),
    queryFn: ({ signal }) => read((signal) => api.GET('/api/stock-locations', { params: { query }, signal }), signal),
  });
}

export function useLocation(id: number) {
  return useQuery({
    queryKey: locationKeys.one(id),
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/stock-locations/{id}', { params: { path: { id } }, signal }), signal),
  });
}
