import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useFormat } from '@/shared/format';
import { DataTable, QueryView, Section, StatusBadge, type Column } from '@/shared/ui';
import { useItemBoms } from './queries';
import { revisionTone, useInEffect, type Bom, type BomSummary } from './values';

/** Every revision of the item's BOM, this one included but not linked: the way to the others without the list. */
export function BomRevisions({ bom }: { bom: Bom }) {
  const { t } = useTranslation();
  const format = useFormat();
  const inEffect = useInEffect();
  const revisions = useItemBoms(bom.itemId);

  const columns: Column<BomSummary>[] = [
    {
      key: 'revision',
      header: t('manufacturing:boms.fields.revision'),
      cell: (row) =>
        row.bomId === bom.bomId ? (
          <span aria-current="page">{t('manufacturing:revisions.this', { revision: row.revision })}</span>
        ) : (
          <Link to={`../${row.bomId}`}>{row.revision}</Link>
        ),
    },
    {
      key: 'status',
      header: t('manufacturing:boms.fields.status'),
      cell: (row) => <StatusBadge label={row.statusLabel} tone={revisionTone(row.status)} />,
    },
    {
      key: 'effective',
      nowrap: true,
      header: t('manufacturing:boms.fields.inEffect'),
      cell: (row) => inEffect(row.effectiveFrom, row.effectiveTo),
    },
    {
      key: 'lines',
      header: t('manufacturing:boms.fields.lineCount'),
      align: 'end',
      cell: (row) => format.quantity(row.lineCount),
    },
  ];

  return (
    <Section title={t('manufacturing:revisions.title', { item: bom.itemCode })}>
      <QueryView query={revisions}>
        {(page) => (
          <DataTable
            caption={t('manufacturing:revisions.title', { item: bom.itemCode })}
            columns={columns}
            rows={page.items}
            rowKey={(row) => row.bomId}
          />
        )}
      </QueryView>
    </Section>
  );
}
