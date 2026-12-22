import { useQuery } from '@tanstack/react-query';
import { api, read } from '@/shared/api/client';

/** Query keys: a save reloads everything under `all`. */
export const userKeys = {
  all: ['admin', 'users'] as const,
  list: (query: PageQuery) => [...userKeys.all, 'list', query] as const,
  one: (id: number) => [...userKeys.all, 'one', id] as const,
};

interface PageQuery {
  page: number;
  pageSize: number;
}

/** Accounts by username, a page at a time. */
export function useUsers(query: PageQuery) {
  return useQuery({
    queryKey: userKeys.list(query),
    queryFn: ({ signal }) => read((signal) => api.GET('/api/users', { params: { query }, signal }), signal),
  });
}

/**
 * Every account (the API's largest page), to mark the employees that already have one. A company has far fewer; past
 * 200 the API's 409 employee_has_account still catches the rest.
 */
export function useAllUsers() {
  return useUsers({ page: 1, pageSize: 200 });
}

export function useUser(id: number) {
  return useQuery({
    queryKey: userKeys.one(id),
    queryFn: ({ signal }) => read((signal) => api.GET('/api/users/{id}', { params: { path: { id } }, signal }), signal),
  });
}

/** Active employees matching the search (number or name), the first 20 by number. */
export function useEmployeeSearch(search: string) {
  const query = { search: search || undefined, page: 1, pageSize: 20 };
  return useQuery({
    queryKey: ['admin', 'employees', query],
    queryFn: ({ signal }) => read((signal) => api.GET('/api/employees', { params: { query }, signal }), signal),
  });
}
