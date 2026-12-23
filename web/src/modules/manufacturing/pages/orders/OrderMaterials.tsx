import { useId, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { saveRequest, useSave, type Save } from '@/shared/api/saves';
import { useFormat } from '@/shared/format';
import {
  Button,
  DataTable,
  DateField,
  Dialog,
  Message,
  NumberField,
  SaveBar,
  Section,
  SelectField,
  type Column,
  type SelectOption,
} from '@/shared/ui';
import { orderKeys, stockKey, useLocations, useStockOfItem } from './queries';
import {
  allows,
  materialValues,
  quantityOf,
  showsSave,
  type MaterialRequest,
  type MaterialValues,
  type Order,
  type OrderComponent,
  type OrderPart,
} from './values';

type Kind = 'issue' | 'return';
type Posting = { kind: Kind; component: OrderComponent };

const paths = {
  issue: '/api/production-orders/{id}/material-issues',
  return: '/api/production-orders/{id}/material-returns',
} as const;

/**
 * The materials the order needs, from its BOM with scrap (MFG-11, MFG-15), and how much of each it holds. Material is
 * issued from a location while the order is released or in progress (MFG-14), and what it didn't use goes back.
 */
export function OrderMaterials({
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
  const can = allows(order);
  const [posting, setPosting] = useState<Posting | null>(null);
  const save = useSave({
    id: `manufacturing.order.${id}.material`,
    refresh: [orderKeys.all, stockKey],
    onSaved: () => setPosting(null),
  });
  const locked = busy || save.locked;

  // A pending save from before a reload reopens its dialog, with its own request: Retry sends that one again.
  const pending = save.pending;
  const pendingBody = pending?.body as MaterialRequest | undefined;
  const pendingComponent = order.components.find((one) => one.componentItemId === pendingBody?.componentItemId);
  const open: Posting | null =
    posting ??
    (pending && pendingComponent
      ? { kind: pending.path === paths.return ? 'return' : 'issue', component: pendingComponent }
      : null);

  function start(next: Posting) {
    if (save.status === 'saved' || save.status === 'refused') save.reset();
    onAction('materials');
    setPosting(next);
  }

  const columns: Column<OrderComponent>[] = [
    {
      key: 'material',
      header: t('manufacturing:orders.materials.material'),
      cell: (row) => `${row.itemCode} – ${row.itemName}`,
    },
    {
      key: 'required',
      header: t('manufacturing:orders.materials.required'),
      align: 'end',
      nowrap: true,
      cell: (row) => format.quantity(row.requiredQuantity, row.unitLabel),
    },
    {
      key: 'issued',
      header: t('manufacturing:orders.materials.issued'),
      align: 'end',
      nowrap: true,
      cell: (row) => format.quantity(row.issuedQuantity, row.unitLabel),
    },
    {
      key: 'toIssue',
      header: t('manufacturing:orders.materials.toIssue'),
      align: 'end',
      nowrap: true,
      cell: (row) => format.quantity(Math.max(row.requiredQuantity - row.issuedQuantity, 0), row.unitLabel),
    },
    ...(canWrite && (can.issue || can.return)
      ? [
          {
            key: 'actions',
            header: <span className="visually-hidden">{t('manufacturing:orders.materials.actions')}</span>,
            align: 'end' as const,
            cell: (row: OrderComponent) => (
              <>
                {can.issue && row.issuedQuantity < row.requiredQuantity && (
                  <Button variant="ghost" disabled={locked} onClick={() => start({ kind: 'issue', component: row })}>
                    {t('manufacturing:orders.materials.issue')}
                  </Button>
                )}{' '}
                {can.return && row.issuedQuantity > 0 && (
                  <Button variant="ghost" disabled={locked} onClick={() => start({ kind: 'return', component: row })}>
                    {t('manufacturing:orders.materials.return')}
                  </Button>
                )}
              </>
            ),
          },
        ]
      : []),
  ];

  // Each order's material is rounded up, so small ones can require more together than one order for the same quantity.
  // Later orders may still make up for it. While this one is open, something can be done about it.
  const extra = can.handOver ? order.components.filter((one) => one.splitExtraQuantity > 0) : [];

  return (
    <Section title={t('manufacturing:orders.materials.title')} description={t('manufacturing:orders.materials.note')}>
      {extra.length > 0 && (
        <Message tone="warning">
          {t('manufacturing:orders.materials.splitExtra', {
            materials: extra
              .map((one) =>
                t('manufacturing:orders.materials.splitExtraItem', {
                  quantity: format.quantity(one.splitExtraQuantity, one.unitLabel),
                  material: `${one.itemCode} – ${one.itemName}`,
                }),
              )
              .join('; '),
          })}
        </Message>
      )}
      {order.components.length === 0 ? (
        <p className="ui-state">{t('manufacturing:orders.materials.empty')}</p>
      ) : (
        <DataTable
          caption={t('manufacturing:orders.materials.title')}
          columns={columns}
          rows={order.components}
          rowKey={(row) => row.componentItemId}
        />
      )}
      {!open && showsSave(save.status, 'materials', latest) && <SaveBar save={save} />}
      {open && (
        <MaterialForm
          key={`${open.kind}-${open.component.componentItemId}`}
          kind={open.kind}
          component={open.component}
          initial={materialValues(
            pendingBody ?? {
              componentItemId: open.component.componentItemId,
              quantity:
                open.kind === 'issue'
                  ? Math.max(open.component.requiredQuantity - open.component.issuedQuantity, 0)
                  : undefined,
            },
            format,
          )}
          save={save}
          blocked={busy}
          onClose={() => {
            if (save.status === 'refused') save.reset(); // a refusal belongs to the dialog that was closed
            setPosting(null);
          }}
          onSubmit={(body) => void save.save(saveRequest('post', paths[open.kind], { params: { path: { id } }, body }))}
        />
      )}
    </Section>
  );
}

/** Issues or returns one material: from or to which location, how much, and on which day (today if left empty). */
function MaterialForm({
  kind,
  component,
  initial,
  save,
  blocked,
  onSubmit,
  onClose,
}: {
  kind: Kind;
  component: OrderComponent;
  initial: MaterialValues;
  save: Save<unknown>;
  /** Something else about the order isn't settled, or it is being read again. Typing goes on; sending waits. */
  blocked: boolean;
  onSubmit: (request: MaterialRequest) => void;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const formId = useId();
  const [values, setValues] = useState(initial);
  const [errors, setErrors] = useState<Partial<Record<keyof MaterialValues, string>>>({});
  const locations = useLocations();
  const stock = useStockOfItem(component.componentItemId);

  const onHand = new Map((stock.data?.items ?? []).map((row) => [row.locationId, row.quantity]));
  const options: SelectOption[] = (locations.data?.items ?? []).map((location) => ({
    value: String(location.locationId),
    label: t('manufacturing:orders.materials.locationOption', {
      location: `${location.locationCode} – ${location.locationName}`,
      onHand: format.quantity(onHand.get(location.locationId) ?? 0, component.unitLabel),
    }),
  }));

  const change = (field: keyof MaterialValues) => (event: { target: { value: string } }) =>
    setValues((previous) => ({ ...previous, [field]: event.target.value }));

  function submit(event: FormEvent) {
    event.preventDefault();
    if (blocked) return; // Enter in a field
    const quantity = quantityOf(values.quantity);
    const found: Partial<Record<keyof MaterialValues, string>> = {};
    if (!values.locationId) found.locationId = t('shared:fields.required');
    if (quantity === null) found.quantity = t('shared:fields.required');
    else if (Number.isNaN(quantity)) found.quantity = t('shared:fields.number');
    setErrors(found);
    if (Object.keys(found).length > 0) return;
    onSubmit({
      componentItemId: component.componentItemId,
      locationId: Number(values.locationId),
      quantity: quantity!,
      date: values.date || null,
    });
  }

  const api = save.fieldErrors;
  const name = `${component.itemCode} – ${component.itemName}`;
  return (
    <Dialog
      title={t(`manufacturing:orders.materials.${kind}Title`, { material: name })}
      onClose={() => !save.locked && onClose()}
      actions={
        <>
          <Button onClick={onClose} disabled={save.locked}>
            {t('shared:actions.cancel')}
          </Button>
          <Button type="submit" form={formId} variant="primary" disabled={save.locked || blocked}>
            {t(`manufacturing:orders.materials.${kind}`)}
          </Button>
        </>
      }
    >
      <form id={formId} className="ui-stack" onSubmit={submit} noValidate>
        <p>
          {t('manufacturing:orders.materials.standing', {
            required: format.quantity(component.requiredQuantity, component.unitLabel),
            issued: format.quantity(component.issuedQuantity, component.unitLabel),
          })}
        </p>
        <fieldset disabled={save.locked} className="ui-form">
          <SelectField
            label={t(`manufacturing:orders.materials.${kind}Location`)}
            value={values.locationId}
            onChange={change('locationId')}
            options={options}
            placeholder={t('manufacturing:orders.chooseLocation')}
            error={errors.locationId ?? api.locationId}
          />
          <NumberField
            label={t('manufacturing:orders.materials.quantity')}
            hint={t('manufacturing:plans.lines.quantityHint', { unit: component.unitLabel })}
            value={values.quantity}
            onChange={change('quantity')}
            error={errors.quantity ?? api.quantity}
          />
          <DateField
            label={t('manufacturing:orders.date')}
            hint={t('manufacturing:orders.dateHint')}
            optional
            value={values.date}
            onChange={change('date')}
            error={api.date}
          />
        </fieldset>
        <SaveBar save={save} />
      </form>
    </Dialog>
  );
}
