import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useFormat } from '@/shared/format';
import { useListParams } from '@/shared/list-params';
import { Button, DataTable, DateField, PageHeader, Pager, QueryView, SelectField, type Column } from '@/shared/ui';
import { useOrder } from '../orders/queries';
import { useManufacturableItems } from '../plans/queries';
import { useAllLocations, useProductionReceipts } from './queries';
import { dayFilter, idFilter, type ProductionReceiptRow } from './values';

/**
 * Finished goods received from production, the latest day first, each with its receipt ID: the same rows as
 * database/reports/p2m/production-receipts.sql in psql. Filtered by day, item, location and, from an order, that order.
 */
export function ProductionReceiptsPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const list = useListParams({ from: '', to: '', itemId: '', locationId: '', productionOrderId: '' });
  const orderId = idFilter(list.filters.productionOrderId);
  const items = useManufacturableItems();
  const locations = useAllLocations();
  const report = useProductionReceipts({
    from: dayFilter(list.filters.from),
    to: dayFilter(list.filters.to),
    itemId: idFilter(list.filters.itemId),
    locationId: idFilter(list.filters.locationId),
    productionOrderId: orderId,
    page: list.page,
    pageSize: list.pageSize,
  });
  const filtered = Object.values(list.filters).some((value) => value !== '');

  const columns: Column<ProductionReceiptRow>[] = [
    {
      key: 'id',
      header: t('manufacturing:reports.productionReceipts.id'),
      align: 'end',
      nowrap: true,
      cell: (row) => row.productionReceiptId,
    },
    {
      key: 'receivedOn',
      header: t('manufacturing:reports.productionReceipts.receivedOn'),
      nowrap: true,
      cell: (row) => format.date(row.receivedOn),
    },
    {
      key: 'order',
      header: t('manufacturing:orders.fields.number'),
      nowrap: true,
      cell: (row) => <Link to={`/manufacturing/orders/${row.productionOrderId}`}>{row.orderNo}</Link>,
    },
    { key: 'item', header: t('manufacturing:orders.fields.item'), cell: (row) => `${row.itemCode} – ${row.itemName}` },
    {
      key: 'quantity',
      header: t('manufacturing:reports.productionReceipts.quantity'),
      align: 'end',
      nowrap: true,
      cell: (row) => format.quantity(row.quantity, row.unitLabel),
    },
    {
      key: 'soFar',
      header: t('manufacturing:reports.productionReceipts.soFar'),
      align: 'end',
      nowrap: true,
      cell: (row) =>
        t('manufacturing:orders.ofPlanned', {
          received: format.quantity(row.receivedSoFar),
          planned: format.quantity(row.plannedQuantity, row.unitLabel),
        }),
    },
    {
      key: 'location',
      header: t('manufacturing:reports.productionReceipts.location'),
      nowrap: true,
      cell: (row) => row.locationCode,
    },
    {
      key: 'inspectedBy',
      header: t('manufacturing:reports.productionReceipts.inspectedBy'),
      cell: (row) => (row.inspectedByName ? `${row.inspectedByName} (${row.inspectedByNo})` : ''),
    },
    { key: 'notes', header: t('manufacturing:reports.productionReceipts.notes'), cell: (row) => row.notes ?? '' },
  ];

  return (
    <div className="ui-stack">
      <PageHeader
        title={t('manufacturing:reports.productionReceipts.title')}
        description={t('manufacturing:reports.productionReceipts.description')}
        back=".."
      />
      <div className="ui-filters">
        <DateField
          label={t('manufacturing:reports.productionReceipts.from')}
          optional
          value={list.filters.from}
          onChange={(event) => list.setFilter('from', event.target.value)}
        />
        <DateField
          label={t('manufacturing:reports.productionReceipts.to')}
          optional
          value={list.filters.to}
          onChange={(event) => list.setFilter('to', event.target.value)}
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
          label={t('manufacturing:reports.productionReceipts.location')}
          value={list.filters.locationId}
          onChange={(event) => list.setFilter('locationId', event.target.value)}
          placeholder={t('manufacturing:reports.productionReceipts.allLocations')}
          options={(locations.data?.items ?? []).map((location) => ({
            value: String(location.locationId),
            label: `${location.locationCode} – ${location.locationName}`,
          }))}
        />
        {orderId !== undefined && (
          <OrderFilter orderId={orderId} onClear={() => list.setFilter('productionOrderId', '')} />
        )}
      </div>
      <QueryView
        query={report}
        isEmpty={(page) => page.total === 0}
        empty={filtered ? t('shared:states.emptyFiltered') : t('manufacturing:reports.productionReceipts.empty')}
      >
        {(page) => (
          <>
            <DataTable
              caption={t('manufacturing:reports.productionReceipts.title')}
              columns={columns}
              rows={page.items}
              rowKey={(row) => row.productionReceiptId}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onPage={list.setPage} />
          </>
        )}
      </QueryView>
    </div>
  );
}

/** "Only UE-2026-0005", with a way back to every order's receipts. */
function OrderFilter({ orderId, onClear }: { orderId: number; onClear: () => void }) {
  const { t } = useTranslation();
  const order = useOrder(orderId);
  return (
    <p className="ui-row">
      <span>
        {t('manufacturing:reports.productionReceipts.onlyOrder', { order: order.data?.orderNo ?? `#${orderId}` })}
      </span>
      <Button variant="ghost" onClick={onClear}>
        {t('manufacturing:reports.productionReceipts.allOrders')}
      </Button>
    </p>
  );
}
