import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Button } from './Button';

export interface Column<Row> {
  key: string;
  header: ReactNode;
  cell: (row: Row) => ReactNode;
  /** end: numbers and amounts, right-aligned with even digits, kept on one line. */
  align?: 'start' | 'end';
  /** Keeps the cell on one line, for dates and codes. */
  nowrap?: boolean;
}

function cellClass(column: Column<never>): string | undefined {
  if (column.align === 'end') return 'ui-table__end';
  return column.nowrap ? 'ui-table__nowrap' : undefined;
}

/** A table of rows from the API. Link a row's main cell to its details page. */
export function DataTable<Row>({
  caption,
  columns,
  rows,
  rowKey,
}: {
  /** Read by screen readers. */
  caption: string;
  columns: readonly Column<Row>[];
  rows: readonly Row[];
  rowKey: (row: Row) => string | number;
}) {
  return (
    <div className="ui-table-wrap">
      <table className="ui-table">
        <caption className="visually-hidden">{caption}</caption>
        <thead>
          <tr>
            {columns.map((column) => (
              <th key={column.key} scope="col" className={cellClass(column)}>
                {column.header}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {rows.map((row) => (
            <tr key={rowKey(row)}>
              {columns.map((column) => (
                <td key={column.key} className={cellClass(column)}>
                  {column.cell(row)}
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

/** Which rows of how many, and the previous and next pages. The API pages; the browser never does. */
export function Pager({
  page,
  pageSize,
  total,
  onPage,
}: {
  page: number;
  pageSize: number;
  total: number;
  onPage: (page: number) => void;
}) {
  const { t } = useTranslation();
  const pages = Math.max(1, Math.ceil(total / pageSize));
  const from = total === 0 ? 0 : (page - 1) * pageSize + 1;
  const to = Math.min(total, page * pageSize);
  return (
    <nav className="ui-pager" aria-label={t('shared:list.pages')}>
      <span>{t('shared:list.rows', { from, to, total })}</span>
      <span className="ui-row">
        <Button variant="ghost" disabled={page <= 1} onClick={() => onPage(page - 1)}>
          {t('shared:list.previous')}
        </Button>
        <span>{t('shared:list.page', { page, pages })}</span>
        <Button variant="ghost" disabled={page >= pages} onClick={() => onPage(page + 1)}>
          {t('shared:list.next')}
        </Button>
      </span>
    </nav>
  );
}
