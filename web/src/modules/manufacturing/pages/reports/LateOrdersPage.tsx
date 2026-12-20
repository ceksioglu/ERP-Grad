import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useFormat } from '@/shared/format';
import { useListParams } from '@/shared/list-params';
import { DataTable, DateField, PageHeader, Pager, QueryView, SelectField, StatusBadge, type Column } from '@/shared/ui';
import { employeeLabel, statusTone } from '../orders/values';
import { useActiveEmployees } from '../orders/queries';
import { useManufacturableItems } from '../plans/queries';
import { useLateOrders } from './queries';
import { dayFilter, idFilter, lateKinds, lateTone, type LateOrderRow } from './values';

/**
 * Late production orders, most days late first: overdue ones (still open past their planned finish) and ones that
 * finished late. Filtered by kind, item, responsible employee and planned finish; the filters stay in the address.
 */
export function LateOrdersPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const list = useListParams({ kind: '', itemId: '', responsibleEmployeeId: '', from: '', to: '' });
  const kind = lateKinds.find((value) => value === list.filters.kind);
  const items = useManufacturableItems();
  const employees = useActiveEmployees();
  const report = useLateOrders({
    kind,
    itemId: idFilter(list.filters.itemId),
    responsibleEmployeeId: idFilter(list.filters.responsibleEmployeeId),
    from: dayFilter(list.filters.from),
    to: dayFilter(list.filters.to),
    page: list.page,
    pageSize: list.pageSize,
  });
  const filtered = Object.values(list.filters).some((value) => value !== '');

  const columns: Column<LateOrderRow>[] = [
    {
      key: 'kind',
      header: t('manufacturing:reports.lateOrders.kind'),
      cell: (row) => <StatusBadge label={row.kindLabel} tone={lateTone(row.kind)} />,
    },
    {
      key: 'daysLate',
      header: t('manufacturing:reports.lateOrders.daysLate'),
      align: 'end',
      nowrap: true,
      cell: (row) => t('manufacturing:reports.lateOrders.days', { count: row.daysLate }),
    },
    {
      key: 'order',
      header: t('manufacturing:orders.fields.number'),
      nowrap: true,
      cell: (row) => <Link to={`/manufacturing/orders/${row.productionOrderId}`}>{row.orderNo}</Link>,
    },
    { key: 'item', header: t('manufacturing:orders.fields.item'), cell: (row) => `${row.itemCode} – ${row.itemName}` },
    {
      key: 'plannedFinish',
      header: t('manufacturing:reports.lateOrders.plannedFinish'),
      nowrap: true,
      cell: (row) => format.date(row.plannedFinishDate),
    },
    {
      key: 'actualFinish',
      header: t('manufacturing:reports.lateOrders.actualFinish'),
      nowrap: true,
      cell: (row) =>
        row.actualFinishDate ? format.date(row.actualFinishDate) : t('manufacturing:reports.lateOrders.open'),
    },
    {
      key: 'received',
      header: t('manufacturing:orders.fields.receivedOfPlanned'),
      align: 'end',
      nowrap: true,
      cell: (row) =>
        t('manufacturing:orders.ofPlanned', {
          received: format.quantity(row.receivedQuantity),
          planned: format.quantity(row.plannedQuantity, row.unitLabel),
        }),
    },
    {
      key: 'status',
      header: t('manufacturing:orders.fields.status'),
      cell: (row) => <StatusBadge label={row.statusLabel} tone={statusTone(row.status)} />,
    },
    {
      key: 'responsible',
      header: t('manufacturing:reports.lateOrders.responsible'),
      cell: (row) => `${row.responsibleName} (${row.responsibleNo})`,
    },
  ];

  return (
    <div className="ui-stack">
      <PageHeader
        title={t('manufacturing:reports.lateOrders.title')}
        description={t('manufacturing:reports.lateOrders.description')}
        back=".."
      />
      <div className="ui-filters">
        <SelectField
          label={t('manufacturing:reports.lateOrders.kind')}
          value={kind ?? ''}
          onChange={(event) => list.setFilter('kind', event.target.value)}
          placeholder={t('manufacturing:reports.lateOrders.allKinds')}
          options={lateKinds.map((value) => ({ value, label: t(`manufacturing:reports.lateOrders.kinds.${value}`) }))}
        />
        <SelectField
          label={t('manufacturing:orders.fields.item')}
          value={list.filters.itemId}
          onChange={(event) => list.setFilter('itemId', event.target.value)}
          placeholder={t('manufacturing:reports.allItems')}
          options={(items.data?.items ?? []).map((item) => ({
            value: String(item.itemId),
            label: `${item.itemCode} – ${item.itemName}`,
          }))}
        />
        <SelectField
          label={t('manufacturing:reports.lateOrders.responsible')}
          value={list.filters.responsibleEmployeeId}
          onChange={(event) => list.setFilter('responsibleEmployeeId', event.target.value)}
          placeholder={t('manufacturing:reports.lateOrders.everyone')}
          options={(employees.data?.items ?? []).map((employee) => ({
            value: String(employee.employeeId),
            label: employeeLabel(employee),
          }))}
        />
        <DateField
          label={t('manufacturing:reports.lateOrders.finishFrom')}
          optional
          value={list.filters.from}
          onChange={(event) => list.setFilter('from', event.target.value)}
        />
        <DateField
          label={t('manufacturing:reports.lateOrders.finishTo')}
          optional
          value={list.filters.to}
          onChange={(event) => list.setFilter('to', event.target.value)}
        />
      </div>
      <QueryView
        query={report}
        isEmpty={(page) => page.total === 0}
        empty={filtered ? t('shared:states.emptyFiltered') : t('manufacturing:reports.lateOrders.empty')}
      >
        {(page) => (
          <>
            <DataTable
              caption={t('manufacturing:reports.lateOrders.title')}
              columns={columns}
              rows={page.items}
              rowKey={(row) => row.productionOrderId}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onPage={list.setPage} />
          </>
        )}
      </QueryView>
    </div>
  );
}
