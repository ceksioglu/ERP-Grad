import { useTranslation } from 'react-i18next';
import { useParams } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { ConfirmButton, PageHeader, QueryView, SaveBar, StatusBadge } from '@/shared/ui';
import { OrderInvoices } from '../invoices/OrderInvoices';
import { OrderShipments } from '../shipments/OrderShipments';
import { useLineSaves } from './line-saves';
import { CustomerName } from './names';
import { OrderLines } from './OrderLines';
import { orderKeys, useOrder } from './queries';
import { statusTone, type Order } from './values';

/** One customer order: a draft's lines are worked on here until it's confirmed; then they show how far it is, with its shipments and invoices. */
export function OrderPage() {
  const id = Number(useParams().id);
  const order = useOrder(id);
  return (
    <QueryView query={order}>
      {(details) => <OrderDetails order={details} reloading={order.fetchStatus !== 'idle'} />}
    </QueryView>
  );
}

/** `reloading`: the order is being read again, or waits for a connection to do so. Nothing is sent until it's current. */
function OrderDetails({ order, reloading }: { order: Order; reloading: boolean }) {
  const { t } = useTranslation();
  const format = useFormat();
  const canWrite = useCan('Write.Sales');
  const id = order.orderId;
  const editable = canWrite && order.status === 'DRAFT';
  const confirm = useSave({ id: `sales.order.${id}.confirm`, refresh: [orderKeys.all] });
  const lines = useLineSaves(id);
  // Confirming makes the lines final, so it waits until every line change is settled and the lines shown are current.
  const unsettled = lines.locked || reloading;

  return (
    <div className="ui-stack">
      <PageHeader
        title={order.orderNo}
        description={<StatusBadge label={order.statusLabel ?? order.status} tone={statusTone(order.status)} />}
        back=".."
        actions={
          editable &&
          order.lines.length > 0 && (
            <ConfirmButton
              variant="primary"
              confirmVariant="primary"
              disabled={confirm.locked || unsettled}
              busy={confirm.status === 'saving'}
              title={t('sales:orders.confirmTitle', { number: order.orderNo })}
              message={t('sales:orders.confirmMessage')}
              onConfirm={() =>
                void confirm.save(
                  saveRequest('post', '/api/sales-orders/{id}/confirmation', { params: { path: { id } } }),
                )
              }
            >
              {t('sales:orders.confirm')}
            </ConfirmButton>
          )
        }
      />
      {confirm.status !== 'idle' && <SaveBar save={confirm} />}
      <dl className="ui-card ui-details">
        <dt>{t('sales:orders.fields.customer')}</dt>
        <dd>
          <CustomerName id={order.customerId} />
        </dd>
        <dt>{t('sales:orders.fields.orderedOn')}</dt>
        <dd>{format.date(order.orderedOn)}</dd>
        <dt>{t('sales:orders.fields.currency')}</dt>
        <dd>{order.currencyCode}</dd>
      </dl>
      <OrderLines order={order} editable={editable} busy={confirm.locked || reloading} saves={lines} />
      {order.status !== 'DRAFT' && <OrderShipments order={order} reloading={reloading} />}
      {order.status !== 'DRAFT' && <OrderInvoices order={order} />}
    </div>
  );
}
