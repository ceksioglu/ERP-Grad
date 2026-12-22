import { useId, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { saveRequest, useSave, type Save } from '@/shared/api/saves';
import { useFormat } from '@/shared/format';
import {
  Button,
  DataTable,
  DateField,
  Dialog,
  Message,
  NumberField,
  QueryView,
  SaveBar,
  Section,
  SelectField,
  StatusBadge,
  TextField,
  type Column,
  type SelectOption,
} from '@/shared/ui';
import { planKeys } from '../plans/queries';
import { orderKeys, stockKey, useItem, useLocations, useOrderReceipts, useOrderUnits } from './queries';
import {
  allows,
  quantityOf,
  receiptValues,
  showsSave,
  splitSerialNumbers,
  type ItemUnit,
  type Order,
  type OrderPart,
  type ReceiptRequest,
  type ReceiptRow,
  type ReceiptValues,
} from './values';

/**
 * Finished goods received from the order into stock (MFG-16 to MFG-19), the latest first. Each receipt is a row of the
 * production receipts report, so the psql command under the table finds the same rows in the database.
 */
export function OrderReceipts({
  order,
  canWrite,
  busy,
  latest,
  onAction,
}: {
  order: Order;
  canWrite: boolean;
  /** Something else about the order isn't settled, or it is being read again: nothing starts or is sent. */
  busy: boolean;
  latest: OrderPart | null;
  onAction: (part: OrderPart) => void;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const id = order.productionOrderId;
  const item = useItem(order.itemId);
  const serialized = item.data?.isSerialized === true;
  const receipts = useOrderReceipts(id);
  const units = useOrderUnits(id, serialized);
  const [receiving, setReceiving] = useState(false);
  const [lastReceipt, setLastReceipt] = useState<number | null>(null);
  const save = useSave<{ productionReceiptId: number }>({
    id: `manufacturing.order.${id}.receipt`,
    // A receipt raises the order's received quantity, the stock, the plan's progress and the serial numbers.
    refresh: [orderKeys.all, stockKey, planKeys.all],
    onSaved: (posted) => {
      setLastReceipt(posted.productionReceiptId);
      setReceiving(false);
    },
  });
  const locked = busy || save.locked;
  const pendingBody = save.pending?.body as ReceiptRequest | undefined;
  const open = receiving || pendingBody !== undefined;
  const left = Math.max(order.plannedQuantity - order.receivedQuantity, 0);

  const columns: Column<ReceiptRow>[] = [
    {
      key: 'id',
      nowrap: true,
      header: t('manufacturing:orders.receipts.id'),
      cell: (row) => `#${row.productionReceiptId}`,
    },
    {
      key: 'date',
      nowrap: true,
      header: t('manufacturing:orders.receipts.date'),
      cell: (row) => format.date(row.receivedOn),
    },
    {
      key: 'location',
      nowrap: true,
      header: t('manufacturing:orders.receipts.location'),
      cell: (row) => row.locationCode,
    },
    {
      key: 'quantity',
      header: t('manufacturing:orders.receipts.quantity'),
      align: 'end',
      nowrap: true,
      cell: (row) => format.quantity(row.quantity, row.unitLabel),
    },
    {
      key: 'soFar',
      header: t('manufacturing:orders.receipts.soFar'),
      align: 'end',
      nowrap: true,
      cell: (row) => format.quantity(row.receivedSoFar, row.unitLabel),
    },
    {
      key: 'inspector',
      header: t('manufacturing:orders.receipts.inspector'),
      cell: (row) => row.inspectedByName ?? '—',
    },
    { key: 'notes', header: t('manufacturing:orders.receipts.notes'), cell: (row) => row.notes ?? '' },
  ];

  const unitColumns: Column<ItemUnit>[] = [
    {
      key: 'serial',
      nowrap: true,
      header: t('manufacturing:orders.receipts.serialNumber'),
      cell: (row) => row.serialNumber,
    },
    {
      key: 'status',
      header: t('manufacturing:orders.receipts.unitStatus'),
      cell: (row) => <StatusBadge label={row.statusLabel} tone={row.status === 'IN_STOCK' ? 'success' : 'neutral'} />,
    },
  ];

  return (
    <Section
      title={t('manufacturing:orders.receipts.title')}
      description={t('manufacturing:orders.receipts.note')}
      actions={
        canWrite &&
        allows(order).receive && (
          <Button
            variant="primary"
            disabled={locked}
            onClick={() => {
              if (save.status === 'saved' || save.status === 'refused') save.reset();
              setLastReceipt(null);
              onAction('receipts');
              setReceiving(true);
            }}
          >
            {t('manufacturing:orders.receipts.receive')}
          </Button>
        )
      }
    >
      <QueryView
        query={receipts}
        isEmpty={({ items }) => items.length === 0}
        empty={t('manufacturing:orders.receipts.empty')}
      >
        {(page) => (
          <DataTable
            caption={t('manufacturing:orders.receipts.title')}
            columns={columns}
            rows={page.items}
            rowKey={(row) => row.productionReceiptId}
          />
        )}
      </QueryView>
      {!open && save.status === 'saved' && (latest ?? 'receipts') === 'receipts' && lastReceipt !== null ? (
        <Message tone="success">{t('manufacturing:orders.receipts.saved', { id: lastReceipt })}</Message>
      ) : (
        !open && showsSave(save.status, 'receipts', latest) && <SaveBar save={save} />
      )}
      <p className="ui-field__hint">
        {t('manufacturing:orders.receipts.report')}{' '}
        <code
          style={{ overflowWrap: 'anywhere' }}
        >{`psql -v from= -v to= -v order_id=${id} -v item_id= -v location_id= -f database/reports/p2m/production-receipts.sql`}</code>{' '}
        <Link to={`/manufacturing/reports/production-receipts?productionOrderId=${id}`}>
          {t('manufacturing:orders.receipts.openReport')}
        </Link>
      </p>
      {serialized && (
        <QueryView
          query={units}
          isEmpty={({ items }) => items.length === 0}
          empty={t('manufacturing:orders.receipts.noUnits')}
        >
          {(page) => (
            <DataTable
              caption={t('manufacturing:orders.receipts.units')}
              columns={unitColumns}
              rows={page.items}
              rowKey={(row) => row.itemUnitId}
            />
          )}
        </QueryView>
      )}
      {open && (
        <ReceiptForm
          order={order}
          serialized={serialized}
          initial={receiptValues(
            // A completed order's receipt is dated no later than the day it completed: start from that day.
            pendingBody ?? { quantity: left, date: order.status === 'COMPLETED' ? order.actualFinishDate : null },
            format,
          )}
          save={save}
          blocked={busy}
          onClose={() => {
            if (save.status === 'refused') save.reset(); // a refusal belongs to the dialog that was closed
            setReceiving(false);
          }}
          onSubmit={(body) =>
            void save.save(
              saveRequest('post', '/api/production-orders/{id}/receipts', { params: { path: { id } }, body }),
            )
          }
        />
      )}
    </Section>
  );
}

/**
 * Finished goods into a location: how much, on which day (today if left empty), what the inspection found, and for a
 * serialized item one serial number per unit (MFG-19). The signed-in employee is the inspector.
 */
function ReceiptForm({
  order,
  serialized,
  initial,
  save,
  blocked,
  onSubmit,
  onClose,
}: {
  order: Order;
  serialized: boolean;
  initial: ReceiptValues;
  save: Save<unknown>;
  /** Something else about the order isn't settled, or it is being read again. Typing goes on; sending waits. */
  blocked: boolean;
  onSubmit: (request: ReceiptRequest) => void;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const formId = useId();
  const [values, setValues] = useState(initial);
  const [errors, setErrors] = useState<Partial<Record<keyof ReceiptValues, string>>>({});
  const locations = useLocations();
  const options: SelectOption[] = (locations.data?.items ?? []).map((location) => ({
    value: String(location.locationId),
    label: `${location.locationCode} – ${location.locationName}`,
  }));
  const serials = splitSerialNumbers(values.serialNumbers);

  const change = (field: keyof ReceiptValues) => (event: { target: { value: string } }) =>
    setValues((previous) => ({ ...previous, [field]: event.target.value }));

  function submit(event: FormEvent) {
    event.preventDefault();
    if (blocked) return; // Enter in a field
    const quantity = quantityOf(values.quantity);
    const found: Partial<Record<keyof ReceiptValues, string>> = {};
    if (!values.locationId) found.locationId = t('shared:fields.required');
    if (quantity === null) found.quantity = t('shared:fields.required');
    else if (Number.isNaN(quantity)) found.quantity = t('shared:fields.number');
    if (serialized && quantity !== null && !Number.isNaN(quantity) && serials.length !== quantity) {
      found.serialNumbers = t('manufacturing:orders.receipts.serialCount', {
        count: serials.length,
        quantity: format.quantity(quantity),
      });
    }
    setErrors(found);
    if (Object.keys(found).length > 0) return;
    onSubmit({
      locationId: Number(values.locationId),
      quantity: quantity!,
      date: values.date || null,
      serialNumbers: serialized ? serials : null,
      notes: values.notes.trim() || null,
    });
  }

  const api = save.fieldErrors;
  return (
    <Dialog
      title={t('manufacturing:orders.receipts.receiveTitle', { number: order.orderNo })}
      onClose={() => !save.locked && onClose()}
      actions={
        <>
          <Button onClick={onClose} disabled={save.locked}>
            {t('shared:actions.cancel')}
          </Button>
          <Button type="submit" form={formId} variant="primary" disabled={save.locked || blocked}>
            {t('manufacturing:orders.receipts.receive')}
          </Button>
        </>
      }
    >
      <form id={formId} className="ui-stack" onSubmit={submit} noValidate>
        <p>
          {t('manufacturing:orders.receipts.standing', {
            received: format.quantity(order.receivedQuantity),
            planned: format.quantity(order.plannedQuantity, order.unitLabel),
          })}
        </p>
        <fieldset disabled={save.locked} className="ui-form">
          <SelectField
            label={t('manufacturing:orders.receipts.location')}
            value={values.locationId}
            onChange={change('locationId')}
            options={options}
            placeholder={t('manufacturing:orders.chooseLocation')}
            error={errors.locationId ?? api.locationId}
          />
          <NumberField
            label={t('manufacturing:orders.receipts.quantity')}
            hint={t('manufacturing:plans.lines.quantityHint', { unit: order.unitLabel })}
            value={values.quantity}
            onChange={change('quantity')}
            error={errors.quantity ?? api.quantity}
          />
          <DateField
            label={t('manufacturing:orders.date')}
            hint={
              order.status === 'COMPLETED' && order.actualFinishDate
                ? t('manufacturing:orders.receipts.lateHint', { date: format.date(order.actualFinishDate) })
                : t('manufacturing:orders.dateHint')
            }
            optional
            value={values.date}
            onChange={change('date')}
            error={api.date}
          />
          {serialized && (
            <TextField
              label={t('manufacturing:orders.receipts.serialNumbers')}
              hint={t('manufacturing:orders.receipts.serialHint', { count: serials.length })}
              value={values.serialNumbers}
              onChange={change('serialNumbers')}
              error={errors.serialNumbers ?? api.serialNumbers}
            />
          )}
          <TextField
            label={t('manufacturing:orders.receipts.notes')}
            optional
            maxLength={2000}
            value={values.notes}
            onChange={change('notes')}
            error={api.notes}
          />
        </fieldset>
        <SaveBar save={save} />
      </form>
    </Dialog>
  );
}
