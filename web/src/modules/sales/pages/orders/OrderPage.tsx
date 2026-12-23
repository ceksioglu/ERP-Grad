import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useParams } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { Button, ConfirmButton, Dialog, Message, PageHeader, QueryView, SaveBar, StatusBadge } from '@/shared/ui';
import { OrderInvoices } from '../invoices/OrderInvoices';
import { OrderShipments } from '../shipments/OrderShipments';
import { useLineSaves } from './line-saves';
import { CustomerName } from './names';
import { OrderLines } from './OrderLines';
import { orderKeys, useOrder, useOrderCancellationEligibility } from './queries';
import { statusTone, type Order } from './values';

/** One customer order: a draft's lines are worked on here until it's confirmed; then they show how far it is, with its shipments and invoices. */
export function OrderPage() {
  const id = Number(useParams().id);
  const order = useOrder(id);
  return (
    <QueryView query={order}>
      {(details) => <OrderDetails key={details.orderId} order={details} reloading={order.fetchStatus !== 'idle'} />}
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
  const cancellation = useSave({ id: `sales.order.${id}.cancel`, refresh: [orderKeys.all] });
  const eligibility = useOrderCancellationEligibility(id);
  const [checking, setChecking] = useState(false);
  const checkingRef = useRef(false);
  const active = useRef(true);
  useEffect(() => {
    active.current = true;
    return () => {
      active.current = false;
    };
  }, []);
  const [asking, setAsking] = useState(false);
  const [checkMessage, setCheckMessage] = useState<{ code: string; planNo?: string }>();
  const unsettled = lines.locked || reloading || cancellation.locked || checking;
  const canCheck = canWrite && order.status === 'CONFIRMED' && !cancellation.locked && !confirm.locked && !unsettled;

  /** A fresh advisory server check precedes both the question and the actual command. The command locks and rechecks. */
  async function checkCancellation(commit: boolean) {
    if (!canCheck || checkingRef.current) return;
    checkingRef.current = true;
    setChecking(true);
    setCheckMessage(undefined);
    setAsking(false);
    try {
      const result = await eligibility.refetch();
      if (!active.current) return;
      if (!result.isSuccess || !result.data) {
        setCheckMessage({ code: 'unknown' });
        return;
      }
      if (!result.data.canCancel) {
        setCheckMessage({ code: result.data.reasonCode ?? 'unknown', planNo: result.data.planNo ?? undefined });
        return;
      }
      if (commit) {
        await cancellation.save(
          saveRequest('post', '/api/sales-orders/{id}/cancellation', { params: { path: { id } } }),
        );
      } else {
        cancellation.reset();
        setAsking(true);
      }
    } finally {
      checkingRef.current = false;
      if (active.current) setChecking(false);
    }
  }

  const reason =
    checkMessage?.code === 'sales_cancellation_production_plan'
      ? t('sales:orders.cancelPlan', { plan: checkMessage.planNo })
      : checkMessage?.code === 'sales_cancellation_shipment_exists'
        ? t('sales:orders.cancelShipment')
        : checkMessage?.code === 'sales_cancellation_requires_confirmed_order'
          ? t('sales:orders.cancelStatus')
          : t('sales:orders.cancelUnknown');

  return (
    <div className="ui-stack">
      <PageHeader
        title={order.orderNo}
        description={<StatusBadge label={order.statusLabel ?? order.status} tone={statusTone(order.status)} />}
        back=".."
        actions={
          editable && order.lines.length > 0 ? (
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
          ) : (
            canWrite &&
            order.status === 'CONFIRMED' && (
              <Button
                variant="secondary"
                disabled={!canCheck}
                busy={checking}
                onClick={() => void checkCancellation(false)}
              >
                {t('sales:orders.cancelCheck')}
              </Button>
            )
          )
        }
      />
      {confirm.status !== 'idle' && <SaveBar save={confirm} />}
      {canWrite && cancellation.status !== 'idle' && <SaveBar save={cancellation} />}
      {canWrite && checkMessage && <Message tone="warning">{reason}</Message>}
      {asking && canWrite && order.status === 'CONFIRMED' && (
        <Dialog
          title={t('sales:orders.cancelTitle', { number: order.orderNo })}
          onClose={() => setAsking(false)}
          actions={
            <>
              <Button onClick={() => setAsking(false)}>{t('shared:actions.cancel')}</Button>
              <Button variant="danger" disabled={!canCheck} onClick={() => void checkCancellation(true)}>
                {t('sales:orders.cancelOrder')}
              </Button>
            </>
          }
        >
          {t('sales:orders.cancelMessage')}
        </Dialog>
      )}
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
      {order.status !== 'DRAFT' && (
        <OrderShipments order={order} reloading={reloading || cancellation.locked || checking} />
      )}
      {order.status !== 'DRAFT' && <OrderInvoices order={order} />}
    </div>
  );
}
