import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useFormat } from '@/shared/format';
import { useListParams } from '@/shared/list-params';
import { DataTable, PageHeader, Pager, QueryView, type Column } from '@/shared/ui';
import type { components } from '@/shared/api/generated/schema';
import { useBelowReorder } from './queries';

type Row = components['schemas']['BelowReorderRow'];

/** Active items whose stock over all locations is below their reorder level, with how much is missing. */
export function BelowReorderPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const list = useListParams({});
  const rows = useBelowReorder({ page: list.page, pageSize: list.pageSize });

  const columns: Column<Row>[] = [
    { key: 'item', header: t('inventory:fields.item'), cell: (row) => `${row.itemCode} – ${row.itemName}` },
    {
      key: 'level',
      header: t('inventory:reorder.level'),
      align: 'end',
      nowrap: true,
      cell: (row) => format.quantity(row.reorderLevel, row.unitLabel),
    },
    {
      key: 'onHand',
      header: t('inventory:reorder.onHand'),
      align: 'end',
      nowrap: true,
      cell: (row) => format.quantity(row.onHand, row.unitLabel),
    },
    {
      key: 'shortfall',
      header: t('inventory:reorder.shortfall'),
      align: 'end',
      nowrap: true,
      cell: (row) => format.quantity(row.shortfall, row.unitLabel),
    },
    {
      key: 'stock',
      header: <span className="visually-hidden">{t('inventory:reorder.stock')}</span>,
      align: 'end',
      nowrap: true,
      cell: (row) => (
        <Link
          to={`/inventory/stock?itemId=${row.itemId}&includeZero=true`}
          aria-label={t('inventory:reorder.stockOf', { item: row.itemCode })}
        >
          {t('inventory:reorder.stock')}
        </Link>
      ),
    },
  ];

  return (
    <div className="ui-stack">
      <PageHeader title={t('inventory:reorder.title')} description={t('inventory:reorder.description')} />
      <QueryView query={rows} isEmpty={(page) => page.total === 0} empty={t('inventory:reorder.empty')}>
        {(page) => (
          <>
            <DataTable
              caption={t('inventory:reorder.title')}
              columns={columns}
              rows={page.items}
              rowKey={(row) => row.itemId}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onPage={list.setPage} />
          </>
        )}
      </QueryView>
    </div>
  );
}
