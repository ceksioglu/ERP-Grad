import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useFormat } from '@/shared/format';
import { DataTable, QueryView, Section, StatusBadge, type Column } from '@/shared/ui';
import { revisionTone } from '../boms/values';
import { useItemRoutings } from './queries';
import type { Routing, RoutingSummary } from './values';

/** Every revision of the item's routing, this one included but not linked: the way to the others without the list. */
export function RoutingRevisions({ routing }: { routing: Routing }) {
  const { t } = useTranslation();
  const format = useFormat();
  const revisions = useItemRoutings(routing.itemId);

  const columns: Column<RoutingSummary>[] = [
    {
      key: 'revision',
      header: t('manufacturing:boms.fields.revision'),
      cell: (row) =>
        row.routingId === routing.routingId ? (
          <span aria-current="page">{t('manufacturing:revisions.this', { revision: row.revision })}</span>
        ) : (
          <Link to={`../${row.routingId}`}>{row.revision}</Link>
        ),
    },
    {
      key: 'status',
      header: t('manufacturing:routings.fields.status'),
      cell: (row) => <StatusBadge label={row.statusLabel} tone={revisionTone(row.status)} />,
    },
    {
      key: 'operations',
      header: t('manufacturing:routings.fields.operationCount'),
      align: 'end',
      cell: (row) => format.quantity(row.operationCount),
    },
  ];

  return (
    <Section title={t('manufacturing:revisions.title', { item: routing.itemCode })}>
      <QueryView query={revisions}>
        {(page) => (
          <DataTable
            caption={t('manufacturing:revisions.title', { item: routing.itemCode })}
            columns={columns}
            rows={page.items}
            rowKey={(row) => row.routingId}
          />
        )}
      </QueryView>
    </Section>
  );
}
