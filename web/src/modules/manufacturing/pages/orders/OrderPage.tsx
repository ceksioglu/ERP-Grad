import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { saveRequest, useSave, type Save } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import {
  Button,
  ConfirmButton,
  Dialog,
  PageHeader,
  QueryView,
  SaveBar,
  SelectField,
  StatusBadge,
  type SelectOption,
} from '@/shared/ui';
import { planKeys } from '../plans/queries';
import { EmployeeName } from './EmployeeName';
import { DatedConfirm } from './DatedConfirm';
import { OrderMaterials } from './OrderMaterials';
import { OrderOperations } from './OrderOperations';
import { OrderReceipts } from './OrderReceipts';
import { orderKeys, stockKey, useActiveEmployees, useOrder } from './queries';
import {
  allows,
  employeeLabel,
  showsSave,
  statusTone,
  type Order,
  type OrderPart,
  type ResponsibleRequest,
} from './values';

/**
 * One production order, top to bottom: what it makes and its status, the material it needs, its operations, and the
 * finished goods received from it. Production moves it along: release, start, issue material, run the operations,
 * receive goods, complete.
 */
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
  const canWrite = useCan('Write.Manufacturing');
  const id = order.productionOrderId;
  const can = allows(order);
  // A status change can move stock (cancelling returns the material) and changes the plan line's assigned quantity.
  const status = useSave({ id: `manufacturing.order.${id}.status`, refresh: [orderKeys.all, planKeys.all, stockKey] });
  const handOver = useSave({
    id: `manufacturing.order.${id}.responsible`,
    refresh: [orderKeys.all],
    onSaved: () => setHandingOver(false),
  });
  const [handingOver, setHandingOver] = useState(false);
  const [latest, setLatest] = useState<OrderPart | null>(null);
  const busy = status.locked || handOver.locked || reloading;

  function release() {
    setLatest('status');
    void status.save(saveRequest('post', '/api/production-orders/{id}/release', { params: { path: { id } } }));
  }

  /** Start, complete and cancel happen on a day: empty means today. */
  function dated(action: 'start' | 'complete' | 'cancel', date: string | null) {
    setLatest('status');
    void status.save(
      saveRequest('post', `/api/production-orders/{id}/${action}`, { params: { path: { id } }, body: { date } }),
    );
  }

  // A start can't be later than material already issued to the order (MFG-14), so say so when there is some.
  const issuedBeforeStart = order.status === 'RELEASED' && order.components.some((one) => one.issuedQuantity > 0);
  const hints = {
    start: t(issuedBeforeStart ? 'manufacturing:orders.actions.startHintIssued' : 'manufacturing:orders.dateHint'),
    complete: t('manufacturing:orders.actions.completeHint'),
    cancel: t('manufacturing:orders.dateHint'),
  };

  const confirm = (action: 'start' | 'complete' | 'cancel', variant: 'primary' | 'secondary') => (
    <DatedConfirm
      key={action}
      variant={variant}
      confirmVariant={action === 'cancel' ? 'danger' : 'primary'}
      disabled={busy}
      busy={status.status === 'saving'}
      title={t(`manufacturing:orders.actions.${action}Title`, { number: order.orderNo })}
      message={t(`manufacturing:orders.actions.${action}Message`)}
      hint={hints[action]}
      onConfirm={(date) => dated(action, date)}
    >
      {t(`manufacturing:orders.actions.${action}`)}
    </DatedConfirm>
  );

  const actions = canWrite && (
    <>
      {can.handOver && (
        <Button
          disabled={busy}
          onClick={() => {
            if (handOver.status === 'saved' || handOver.status === 'refused') handOver.reset();
            setLatest('handOver');
            setHandingOver(true);
          }}
        >
          {t('manufacturing:orders.actions.handOver')}
        </Button>
      )}
      {can.cancel && confirm('cancel', 'secondary')}
      {can.release && (
        <ConfirmButton
          variant="primary"
          confirmVariant="primary"
          disabled={busy}
          busy={status.status === 'saving'}
          title={t('manufacturing:orders.actions.releaseTitle', { number: order.orderNo })}
          message={t('manufacturing:orders.actions.releaseMessage')}
          onConfirm={release}
        >
          {t('manufacturing:orders.actions.release')}
        </ConfirmButton>
      )}
      {can.start && confirm('start', 'primary')}
      {can.complete && confirm('complete', 'primary')}
    </>
  );

  const pendingHandOver = handOver.pending?.body as ResponsibleRequest | undefined;
  return (
    <div className="ui-stack">
      <PageHeader
        title={`${order.orderNo} · ${order.itemCode} – ${order.itemName}`}
        description={<StatusBadge label={order.statusLabel} tone={statusTone(order.status)} />}
        back=".."
        actions={actions}
      />
      {showsSave(status.status, 'status', latest) && <SaveBar save={status} />}
      {!handingOver && !pendingHandOver && showsSave(handOver.status, 'handOver', latest) && (
        <SaveBar save={handOver} />
      )}
      <dl className="ui-card ui-details">
        <dt>{t('manufacturing:orders.fields.plan')}</dt>
        <dd>
          <Link to={`/manufacturing/plans/${order.planId}`}>{order.planNo}</Link>
        </dd>
        <dt>{t('manufacturing:orders.fields.receivedOfPlanned')}</dt>
        <dd>
          {t('manufacturing:orders.ofPlanned', {
            received: format.quantity(order.receivedQuantity),
            planned: format.quantity(order.plannedQuantity, order.unitLabel),
          })}
        </dd>
        <dt>{t('manufacturing:orders.fields.plannedDates')}</dt>
        <dd>{`${format.date(order.plannedStartDate)} – ${format.date(order.plannedFinishDate)}`}</dd>
        {order.actualStartDate && (
          <>
            <dt>{t('manufacturing:orders.fields.started')}</dt>
            <dd>{format.date(order.actualStartDate)}</dd>
          </>
        )}
        {order.actualFinishDate && (
          <>
            <dt>{t('manufacturing:orders.fields.completed')}</dt>
            <dd>{format.date(order.actualFinishDate)}</dd>
          </>
        )}
        <dt>{t('manufacturing:orders.fields.bomAndRouting')}</dt>
        <dd>
          <Link to={`/manufacturing/boms/${order.bomId}`}>
            {t('manufacturing:orders.bomRevision', { revision: order.bomRevision })}
          </Link>
          {', '}
          <Link to={`/manufacturing/routings/${order.routingId}`}>
            {t('manufacturing:orders.routingRevision', { revision: order.routingRevision })}
          </Link>
        </dd>
        <dt>{t('manufacturing:orders.fields.responsible')}</dt>
        <dd>
          <EmployeeName id={order.responsibleEmployeeId} />
        </dd>
      </dl>
      {(handingOver || pendingHandOver) && (
        <HandOverForm
          order={order}
          initial={pendingHandOver?.employeeId ? String(pendingHandOver.employeeId) : ''}
          save={handOver}
          blocked={busy}
          onClose={() => {
            if (handOver.status === 'refused') handOver.reset();
            setHandingOver(false);
          }}
          onSubmit={(body) =>
            void handOver.save(
              saveRequest('put', '/api/production-orders/{id}/responsible', { params: { path: { id } }, body }),
            )
          }
        />
      )}
      <OrderMaterials order={order} canWrite={canWrite} busy={busy} latest={latest} onAction={setLatest} />
      <OrderOperations order={order} canWrite={canWrite} busy={busy} latest={latest} onAction={setLatest} />
      <OrderReceipts order={order} canWrite={canWrite} busy={busy} latest={latest} onAction={setLatest} />
    </div>
  );
}

/** Hands an unfinished order to another active employee, for example before its responsible employee leaves (HR-7). */
function HandOverForm({
  order,
  initial,
  save,
  blocked,
  onSubmit,
  onClose,
}: {
  order: Order;
  initial: string;
  save: Save<unknown>;
  /** Something else about the order isn't settled, or it is being read again. Typing goes on; sending waits. */
  blocked: boolean;
  onSubmit: (request: ResponsibleRequest) => void;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const [employeeId, setEmployeeId] = useState(initial);
  const [error, setError] = useState<string>();
  const employees = useActiveEmployees();
  const options: SelectOption[] = (employees.data?.items ?? [])
    .filter((employee) => employee.employeeId !== order.responsibleEmployeeId)
    .map((employee) => ({ value: String(employee.employeeId), label: employeeLabel(employee) }));

  function submit(event: FormEvent) {
    event.preventDefault();
    if (blocked) return; // Enter in a field
    if (!employeeId) {
      setError(t('shared:fields.required'));
      return;
    }
    setError(undefined);
    onSubmit({ employeeId: Number(employeeId) });
  }

  return (
    <Dialog
      title={t('manufacturing:orders.handOverTitle', { number: order.orderNo })}
      onClose={() => !save.locked && onClose()}
      actions={
        <>
          <Button onClick={onClose} disabled={save.locked}>
            {t('shared:actions.cancel')}
          </Button>
          <Button
            type="submit"
            form="manufacturing-order-hand-over"
            variant="primary"
            disabled={save.locked || blocked}
          >
            {t('manufacturing:orders.actions.handOver')}
          </Button>
        </>
      }
    >
      <form id="manufacturing-order-hand-over" className="ui-stack" onSubmit={submit} noValidate>
        <fieldset disabled={save.locked} className="ui-form">
          <SelectField
            label={t('manufacturing:orders.handOverTo')}
            value={employeeId}
            onChange={(event) => setEmployeeId(event.target.value)}
            options={options}
            placeholder={t('manufacturing:orders.chooseEmployee')}
            hint={t('manufacturing:orders.handOverHint')}
            error={error ?? save.fieldErrors.employeeId}
          />
        </fieldset>
        <SaveBar save={save} />
      </form>
    </Dialog>
  );
}
