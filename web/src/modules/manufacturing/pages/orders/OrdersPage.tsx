import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { useListParams } from '@/shared/list-params';
import {
  Button,
  DataTable,
  LinkButton,
  PageHeader,
  Pager,
  QueryView,
  SelectField,
  StatusBadge,
  type Column,
} from '@/shared/ui';
import { usePlan } from '../plans/queries';
import { useOrders } from './queries';
import { orderStatuses, statusTone, type OrderStatus, type OrderSummary } from './values';

/** Production orders, the latest planned start first, filtered by status and, from a plan's page, by that plan. */
export function OrdersPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const canWrite = useCan('Write.Manufacturing');
  const list = useListParams({ status: '', planId: '' });
  const status = orderStatuses.find((value) => value === list.filters.status);
  const planId = Number(list.filters.planId) > 0 ? Number(list.filters.planId) : undefined;
  const orders = useOrders({ status, planId, page: list.page, pageSize: list.pageSize });

  const columns: Column<OrderSummary>[] = [
    {
      key: 'number',
      nowrap: true,
      header: t('manufacturing:orders.fields.number'),
      cell: (row) => <Link to={String(row.productionOrderId)}>{row.orderNo}</Link>,
    },
    { key: 'item', header: t('manufacturing:orders.fields.item'), cell: (row) => `${row.itemCode} – ${row.itemName}` },
    {
      key: 'received',
      header: t('manufacturing:orders.fields.receivedOfPlanned'),
      align: 'end',
      nowrap: true,
      cell: (row) =>
        t('manufacturing:orders.ofPlanned', {
          received: format.quantity(row.receivedQuantity),
          planned: format.quantity(row.plannedQuantity),
        }),
    },
    {
      key: 'status',
      header: t('manufacturing:orders.fields.status'),
      cell: (row) => <StatusBadge label={row.statusLabel} tone={statusTone(row.status)} />,
    },
    {
      key: 'dates',
      nowrap: true,
      header: t('manufacturing:orders.fields.plannedDates'),
      cell: (row) => `${format.date(row.plannedStartDate)} – ${format.date(row.plannedFinishDate)}`,
    },
  ];

  const filtered = status !== undefined || planId !== undefined;
  return (
    <div className="ui-stack">
      <PageHeader
        title={t('manufacturing:orders.title')}
        description={t('manufacturing:orders.description')}
        actions={
          canWrite && (
            <LinkButton to={planId ? `new?planId=${planId}` : 'new'} variant="primary">
              {t('manufacturing:orders.new')}
            </LinkButton>
          )
        }
      />
      <div className="ui-filters">
        <SelectField
          label={t('manufacturing:orders.fields.status')}
          value={status ?? ''}
          onChange={(event) => list.setFilter('status', event.target.value)}
          placeholder={t('manufacturing:orders.allStatuses')}
          options={orderStatuses.map((value: OrderStatus) => ({
            value,
            label: t(`manufacturing:orders.status.${value}`),
          }))}
        />
        {planId !== undefined && <PlanFilter planId={planId} onClear={() => list.setFilter('planId', '')} />}
      </div>
      <QueryView
        query={orders}
        isEmpty={(page) => page.total === 0}
        empty={filtered ? t('shared:states.emptyFiltered') : t('manufacturing:orders.empty')}
      >
        {(page) => (
          <>
            <DataTable
              caption={t('manufacturing:orders.title')}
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

/** "Only PP-2027-0004", with a way back to every plan's orders. */
function PlanFilter({ planId, onClear }: { planId: number; onClear: () => void }) {
  const { t } = useTranslation();
  const plan = usePlan(planId);
  return (
    <p className="ui-row">
      <span>{t('manufacturing:orders.onlyPlan', { plan: plan.data?.planNo ?? `#${planId}` })}</span>
      <Button variant="ghost" onClick={onClear}>
        {t('manufacturing:orders.allPlans')}
      </Button>
    </p>
  );
}
