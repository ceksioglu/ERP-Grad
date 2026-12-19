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

  const filters = Object.fromEntries(
    Object.entries(defaults).map(([name, fallback]) => [name, search.get(name) ?? fallback]),
  ) as Filters;
  const page = whole(search.get('page'), 1, 100_000);
  const pageSize = whole(search.get('pageSize'), 50, 200);

  function setFilter(name: keyof Filters & string, value: string): void {
    setSearch(
      (current) => {
        const next = new URLSearchParams(current);
        if (value === defaults[name]) next.delete(name);
        else next.set(name, value);
        next.delete('page');
        return next;
      },
      { replace: true },
    );
  }

  function setPage(value: number): void {
    setSearch(
      (current) => {
        const next = new URLSearchParams(current);
        if (value <= 1) next.delete('page');
        else next.set('page', String(value));
        return next;
      },
      { replace: true },
    );
  }

  return { filters, page, pageSize, setFilter, setPage };
}
