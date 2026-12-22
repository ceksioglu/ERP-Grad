import { useState, type FormEvent } from 'react';
import type { TypedSaveRequest } from '@/shared/api/saves';
import { useTranslation } from 'react-i18next';
import { Navigate, useNavigate, useSearchParams } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { parseDecimal, useFormat } from '@/shared/format';
import {
  Button,
  DateField,
  Dialog,
  Message,
  NumberField,
  PageHeader,
  QueryView,
  SaveBar,
  SelectField,
  TextField,
} from '@/shared/ui';
import {
  purchasingKeys,
  stockKey,
  settled,
  useLocations,
  useOrder,
  useOrders,
  type GoodsReceiptRequest,
  type Order,
} from '../../common/queries';
import { idFrom, today } from '../../common/status';

interface LineValues {
  accepted: string;
  rejected: string;
  reason: string;
}

/**
 * Receives a delivery against an approved or sent order, after inspection. Accepted goods enter stock; rejected goods
 * don't, and need a reason. After the save the receipt opens, with its ID for the SQL report.
 */
export function NewReceiptPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const canWrite = useCan('Write.Purchasing');
  const [search, setSearch] = useSearchParams();
  const save = useSave({
    id: 'purchasing.receipt.new',
    refresh: [purchasingKeys.all, stockKey],
    onSaved: (created: { receiptId: number }) => void navigate(`../${created.receiptId}`, { replace: true }),
  });
  const pending = save.pending;
  // After a reload with a save pending, the order comes from the request waiting for Retry.
  const pendingOrderId = pending ? (pending.params?.path as { orderId?: number } | undefined)?.orderId : undefined;
  const orderId = pendingOrderId ?? idFrom(search.get('orderId'));
  const approved = useOrders({ status: 'APPROVED', page: 1, pageSize: 200 });
  const sent = useOrders({ status: 'SENT', page: 1, pageSize: 200 });
  const order = useOrder(orderId);
  const openOrders = [...(sent.data?.items ?? []), ...(approved.data?.items ?? [])];

  if (!canWrite) return <Navigate to=".." replace />;
  return (
    <div className="ui-stack">
      <PageHeader
        title={t('purchasing:receipts.newTitle')}
        description={t('purchasing:receipts.newDescription')}
        back=".."
      />
      <div className="ui-card ui-form">
        <SelectField
          label={t('purchasing:fields.order')}
          value={orderId ? String(orderId) : ''}
          disabled={save.locked}
          onChange={(event) => setSearch(event.target.value ? { orderId: event.target.value } : {}, { replace: true })}
          placeholder={t('purchasing:receipts.chooseOrder')}
          options={openOrders.map((open) => ({
            value: String(open.orderId),
            label: `${open.orderNo} – ${open.supplierName} (${open.statusLabel ?? open.status})`,
          }))}
        />
      </div>
      {!approved.isPending && !sent.isPending && openOrders.length === 0 && (
        <Message tone="info">{t('purchasing:receipts.noOpenOrders')}</Message>
      )}
      {orderId !== undefined && (
        <QueryView query={order}>
          {(found) => (
            <ReceiptForm
              key={found.orderId}
              order={found}
              blocked={!settled(order)}
              initial={pending?.body as GoodsReceiptRequest | undefined}
              save={save}
            />
          )}
        </QueryView>
      )}
      {/* A save waiting for its answer keeps its Retry even when the order can't be shown. */}
      {pending && !order.data && <SaveBar save={save} />}
    </div>
  );
}

function ReceiptForm({
  order,
  initial,
  save,
  blocked,
}: {
  order: Order;
  blocked: boolean;
  initial: GoodsReceiptRequest | undefined;
  save: ReturnType<typeof useSave<{ receiptId: number }>>;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const locations = useLocations();
  const [locationId, setLocationId] = useState(initial?.locationId ? String(initial.locationId) : '');
  const [deliveryNoteNo, setDeliveryNoteNo] = useState(initial?.deliveryNoteNo ?? '');
  const [receivedOn, setReceivedOn] = useState(initial?.receivedOn ?? today());
  const [notes, setNotes] = useState(initial?.notes ?? '');
  const [lines, setLines] = useState<Record<number, LineValues>>(() =>
    Object.fromEntries(
      order.lines.map((line) => {
        const sent = initial?.lines?.find((pendingLine) => pendingLine.orderLineId === line.orderLineId);
        return [
          line.orderLineId,
          sent
            ? {
                accepted: format.numberInput(sent.acceptedQuantity),
                rejected: format.numberInput(sent.rejectedQuantity),
                reason: sent.rejectionReason ?? '',
              }
            : { accepted: '', rejected: '', reason: '' },
        ];
      }),
    ),
  );
  const [errors, setErrors] = useState<Record<string, string>>({});
  // Posting can't be undone: the checked request waits here until it is confirmed.
  const [confirming, setConfirming] = useState<{
    request: TypedSaveRequest<{ receiptId: number }>;
    order: Order;
  } | null>(null);

  const change = (lineId: number, field: keyof LineValues) => (event: { target: { value: string } }) =>
    setLines((previous) => ({ ...previous, [lineId]: { ...previous[lineId]!, [field]: event.target.value } }));

  function submit(event: FormEvent) {
    event.preventDefault();
    if (blocked || save.locked) return;
    const found: Record<string, string> = {};
    if (!locationId) found.locationId = t('shared:fields.required');
    if (!deliveryNoteNo.trim()) found.deliveryNoteNo = t('shared:fields.required');
    const sending: NonNullable<GoodsReceiptRequest['lines']> = [];
    for (const line of order.lines) {
      const values = lines[line.orderLineId]!;
      const accepted = parseDecimal(values.accepted);
      const rejected = parseDecimal(values.rejected);
      if (accepted !== null && Number.isNaN(accepted))
        found[`accepted.${line.orderLineId}`] = t('shared:fields.number');
      if (rejected !== null && Number.isNaN(rejected))
        found[`rejected.${line.orderLineId}`] = t('shared:fields.number');
      if ((rejected ?? 0) > 0 && !values.reason.trim())
        found[`reason.${line.orderLineId}`] = t('purchasing:receipts.reasonRequired');
      if ((accepted ?? 0) > 0 || (rejected ?? 0) > 0)
        sending.push({
          orderLineId: line.orderLineId,
          acceptedQuantity: accepted ?? 0,
          rejectedQuantity: rejected ?? 0,
          rejectionReason: values.reason.trim() || null,
        });
    }
    if (sending.length === 0 && Object.keys(found).length === 0) found.lines = t('purchasing:receipts.noLines');
    setErrors(found);
    if (Object.keys(found).length > 0) return;
    setConfirming({
      order,
      request: saveRequest('post', '/api/purchase-orders/{orderId}/receipts', {
        params: { path: { orderId: order.orderId } },
        body: {
          locationId: Number(locationId),
          deliveryNoteNo: deliveryNoteNo.trim(),
          receivedOn,
          notes: notes.trim() || null,
          lines: sending,
        },
      }),
    });
  }

  const api = save.fieldErrors;
  return (
    <form className="ui-card ui-stack" onSubmit={submit} noValidate>
      <fieldset disabled={save.locked} className="ui-form">
        <SelectField
          label={t('purchasing:receipts.fields.location')}
          value={locationId}
          onChange={(event) => setLocationId(event.target.value)}
          placeholder={t('purchasing:receipts.chooseLocation')}
          options={(locations.data?.items ?? [])
            .filter((location) => location.isActive)
            .map((location) => ({
              value: String(location.locationId),
              label: `${location.locationCode} – ${location.locationName}`,
            }))}
          error={errors.locationId ?? api.locationId}
        />
        <TextField
          label={t('purchasing:receipts.fields.deliveryNoteNo')}
          value={deliveryNoteNo}
          onChange={(event) => setDeliveryNoteNo(event.target.value)}
          maxLength={50}
          error={errors.deliveryNoteNo ?? api.deliveryNoteNo}
        />
        <DateField
          label={t('purchasing:receipts.fields.receivedOn')}
          value={receivedOn}
          onChange={(event) => setReceivedOn(event.target.value)}
          error={api.receivedOn}
        />
        <TextField
          label={t('purchasing:fields.notes')}
          value={notes}
          onChange={(event) => setNotes(event.target.value)}
          optional
          maxLength={2000}
          error={api.notes}
        />
      </fieldset>
      {order.lines.map((line) => (
        <fieldset key={line.orderLineId} disabled={save.locked} className="ui-row">
          <legend>
            {t('purchasing:receipts.lineLegend', {
              item: `${line.itemCode} – ${line.itemName}`,
              open: format.quantity(line.openQuantity),
              ordered: format.quantity(line.quantity),
            })}
          </legend>
          <NumberField
            label={t('purchasing:receipts.fields.accepted')}
            value={lines[line.orderLineId]!.accepted}
            onChange={change(line.orderLineId, 'accepted')}
            error={errors[`accepted.${line.orderLineId}`]}
          />
          <NumberField
            label={t('purchasing:receipts.fields.rejected')}
            value={lines[line.orderLineId]!.rejected}
            onChange={change(line.orderLineId, 'rejected')}
            optional
            error={errors[`rejected.${line.orderLineId}`]}
          />
          <TextField
            label={t('purchasing:receipts.fields.rejectionReason')}
            value={lines[line.orderLineId]!.reason}
            onChange={change(line.orderLineId, 'reason')}
            optional
            maxLength={1000}
            error={errors[`reason.${line.orderLineId}`]}
          />
        </fieldset>
      ))}
      {errors.lines && <Message tone="danger">{errors.lines}</Message>}
      {confirming && (
        <Dialog
          title={t('purchasing:receipts.confirmTitle', { order: order.orderNo })}
          onClose={() => setConfirming(null)}
          actions={
            <>
              <Button onClick={() => setConfirming(null)}>{t('shared:actions.cancel')}</Button>
              <Button
                variant="primary"
                disabled={blocked || save.locked || confirming.order !== order}
                onClick={() => {
                  if (blocked || save.locked || confirming.order !== order) return;
                  const request = confirming.request;
                  setConfirming(null);
                  void save.save(request);
                }}
              >
                {t('purchasing:receipts.post')}
              </Button>
            </>
          }
        >
          {t('purchasing:receipts.confirmMessage')}
          {!blocked && confirming.order !== order && <Message tone="warning">{t('purchasing:reviewChanged')}</Message>}
        </Dialog>
      )}
      <SaveBar save={save}>
        <Button type="submit" variant="primary" disabled={save.locked || blocked}>
          {t('purchasing:receipts.post')}
        </Button>
      </SaveBar>
    </form>
  );
}
