import { useEffect, useRef } from 'react';
import { useSearchParams } from 'react-router';

function whole(value: string | null, fallback: number, max: number): number {
  const number = Number(value);
  return Number.isInteger(number) && number >= 1 ? Math.min(number, max) : fallback;
}

/**
 * A list's filters and page, kept in the address: a reload or a shared link shows the same list
 * (docs/frontend-guide.md, section 6). Filters are strings; a filter at its default stays out of the address.
 * Changing a filter goes back to page 1.
 *
 *   const list = useListParams({ departmentId: '', includeInactive: 'false' });
 */
export function useListParams<Filters extends Record<string, string>>(defaults: Filters) {
  const [search, setSearch] = useSearchParams();
  // The router builds each change on the address the page last showed. Two changes in a row (a delayed search and a
  // category) would lose the first one, so each change starts from the one before it.
  const latest = useRef(search);
  useEffect(() => {
    latest.current = search;
  }, [search]);

  const filters = Object.fromEntries(
    Object.entries(defaults).map(([name, fallback]) => [name, search.get(name) ?? fallback]),
  ) as Filters;
  const page = whole(search.get('page'), 1, 100_000);
  const pageSize = whole(search.get('pageSize'), 50, 200);

  function change(apply: (next: URLSearchParams) => void): void {
    const next = new URLSearchParams(latest.current);
    apply(next);
    latest.current = next;
    setSearch(next, { replace: true });
  }

  function setFilter(name: keyof Filters & string, value: string): void {
    change((next) => {
      if (value === defaults[name]) next.delete(name);
      else next.set(name, value);
      next.delete('page');
    });
  }

  function setPage(value: number): void {
    change((next) => {
      if (value <= 1) next.delete('page');
      else next.set('page', String(value));
    });
  }

  return { filters, page, pageSize, setFilter, setPage };
}

/**
 * placeholderData for a paged list query whose key ends with its query (filters, page and pageSize). While the next
 * page of the same list loads, the current page stays on screen; its pager still shows the page it is. After a filter
 * changes, nothing stays: the old rows would show under the new filters (the balance of today under a past day's
 * heading, with links for that day), so the list shows its loading state until the new answer arrives.
 *
 *   useQuery({ queryKey: [..., query], queryFn, placeholderData: keepPreviousPage(query) });
 */
export function keepPreviousPage(current: { page: number }) {
  return <T>(previous: T | undefined, previousQuery?: { queryKey: readonly unknown[] }): T | undefined => {
    const before = previousQuery?.queryKey.at(-1);
    return typeof before === 'object' && before !== null && sameFilters(before, current) ? previous : undefined;
  };
}

/** The same list apart from its page: every other field has the same value. */
function sameFilters(a: object, b: object): boolean {
  const left = a as Record<string, unknown>;
  const right = b as Record<string, unknown>;
  const names = new Set([...Object.keys(left), ...Object.keys(right)]);
  names.delete('page');
  return [...names].every((name) => left[name] === right[name]);
}
