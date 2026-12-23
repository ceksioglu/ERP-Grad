import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import type { components } from '@/shared/api/generated/schema';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { parseDecimal, useFormat } from '@/shared/format';
import {
  Button,
  CheckboxField,
  DataTable,
  DateField,
  Message,
  NumberField,
  PageHeader,
  QueryView,
  SaveBar,
  Section,
  SelectField,
  StatusBadge,
  type Column,
} from '@/shared/ui';
import { Action } from '../../common/Action';
import {
  purchasingKeys,
  settled,
  useNames,
  useRequisition,
  useSuppliers,
  type Requisition,
} from '../../common/queries';
import { statusTone } from '../../common/status';

type Line = Requisition['lines'][number];

/** One requisition: its lines, submitting and approving it, and ordering it from a supplier once approved. */
export function RequisitionPage() {
  const id = Number(useParams().id);
  const requisition = useRequisition(id);
  return (
    <QueryView query={requisition}>
      {(details) => <RequisitionDetails details={details} blocked={!settled(requisition)} />}
    </QueryView>
  );
}

function RequisitionDetails({ details, blocked }: { details: Requisition; blocked: boolean }) {
  const { t } = useTranslation();
  const format = useFormat();
  const names = useNames();
  const canWrite = useCan('Write.Purchasing');
  const id = details.requisitionId;
  const action = useSave({ id: `purchasing.requisition.${id}.action`, refresh: [purchasingKeys.all] });
  const path = { params: { path: { id } } };
  const no = details.requisitionNo;

  const columns: Column<Line>[] = [
    { key: 'lineNo', header: '#', align: 'end', cell: (row) => row.lineNo },
    { key: 'item', header: t('purchasing:lines.item'), cell: (row) => `${row.itemCode} – ${row.itemName}` },
    {
      key: 'quantity',
      header: t('purchasing:lines.quantity'),
      align: 'end',
      cell: (row) => format.quantity(row.quantity),
    },
    {
      key: 'cost',
      header: t('purchasing:requisitions.fields.estimatedUnitCost'),
      align: 'end',
      cell: (row) => format.money(row.estimatedUnitCost),
    },
    {
      key: 'order',
      header: t('purchasing:fields.order'),
      nowrap: true,
      cell: (row) => row.orderId && <Link to={`/purchasing/orders/${row.orderId}`}>{row.orderNo}</Link>,
    },
  ];

  const actions = canWrite && (
    <>
      {details.status === 'DRAFT' && (
        <Action
          save={action}
          blocked={blocked}
          variant="primary"
          title={t('purchasing:requisitions.submitTitle', { no })}
          message={t('purchasing:requisitions.submitMessage')}
          request={() => saveRequest('post', '/api/purchase-requisitions/{id}/submit', path)}
        >
          {t('purchasing:requisitions.submit')}
        </Action>
      )}
      {details.status === 'SUBMITTED' && (
        <>
          <Action
            save={action}
            blocked={blocked}
            variant="primary"
            title={t('purchasing:requisitions.approveTitle', { no })}
            message={t('purchasing:requisitions.approveMessage')}
            request={() => saveRequest('post', '/api/purchase-requisitions/{id}/approve', path)}
          >
            {t('purchasing:actions.approve')}
          </Action>
          <Action
            save={action}
            blocked={blocked}
            variant="danger"
            title={t('purchasing:requisitions.rejectTitle', { no })}
            message={t('purchasing:requisitions.rejectMessage')}
            request={() => saveRequest('post', '/api/purchase-requisitions/{id}/reject', path)}
          >
            {t('purchasing:actions.reject')}
          </Action>
        </>
      )}
      {(details.status === 'DRAFT' || details.status === 'SUBMITTED') && (
        <Action
          save={action}
          blocked={blocked}
          variant="danger"
          title={t('purchasing:requisitions.cancelTitle', { no })}
          message={t('purchasing:requisitions.cancelMessage')}
          request={() => saveRequest('post', '/api/purchase-requisitions/{id}/cancel', path)}
        >
          {t('purchasing:actions.cancel')}
        </Action>
      )}
    </>
  );

  return (
    <div className="ui-stack">
      <PageHeader
        title={t('purchasing:requisitions.one', { no })}
        description={<StatusBadge label={details.statusLabel ?? details.status} tone={statusTone(details.status)} />}
        back=".."
        actions={actions}
      />
      {action.status !== 'idle' && <SaveBar save={action} />}
      <dl className="ui-card ui-details">
        <dt>{t('purchasing:requisitions.fields.department')}</dt>
        <dd>{names.department(details.departmentId)}</dd>
        <dt>{t('purchasing:requisitions.fields.requestedOn')}</dt>
        <dd>{format.date(details.requestedOn)}</dd>
        <dt>{t('purchasing:requisitions.fields.requiredBy')}</dt>
        <dd>{format.date(details.requiredBy)}</dd>
        <dt>{t('purchasing:requisitions.fields.priority')}</dt>
        <dd>{details.priorityLabel}</dd>
        {details.notes && (
          <>
            <dt>{t('purchasing:fields.notes')}</dt>
            <dd>{details.notes}</dd>
          </>
        )}
      </dl>
      <Section title={t('purchasing:lines.title')}>
        <DataTable
          caption={t('purchasing:lines.title')}
          columns={columns}
          rows={details.lines}
          rowKey={(row) => row.requisitionLineId}
        />
      </Section>
      {canWrite && (
        <OrderFromRequisition
          requisitionId={id}
          lines={details.lines.filter((line) => line.orderId === null)}
          approved={details.status === 'APPROVED'}
          blocked={blocked}
        />
      )}
    </div>
  );
}

type OrderFromRequisitionRequest = components['schemas']['OrderFromRequisitionRequest'];

/**
 * Orders an approved requisition's lines from one supplier. Every line not ordered yet is ticked; untick what another
 * supplier gets. The requisition stays open until all its lines are ordered.
 */
function OrderFromRequisition({
  requisitionId,
  lines,
  approved,
  blocked,
}: {
  requisitionId: number;
  lines: readonly Line[];
  approved: boolean;
  blocked: boolean;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const navigate = useNavigate();
  const suppliers = useSuppliers();
  const save = useSave({
    id: `purchasing.requisition.${requisitionId}.order`,
    refresh: [purchasingKeys.all],
    onSaved: (order: { orderId: number }) => void navigate(`/purchasing/orders/${order.orderId}`),
  });
  const pending = save.pending?.body as OrderFromRequisitionRequest | undefined;
  const [supplierId, setSupplierId] = useState(pending?.supplierId ? String(pending.supplierId) : '');
  const [expectedOn, setExpectedOn] = useState(pending?.expectedOn ?? '');
  // What was unticked, not what's ticked: a line that comes free while the page is open starts ticked like the others.
  const [leftOut, setLeftOut] = useState<ReadonlySet<number>>(
    () =>
      new Set(
        pending?.lines
          ? lines
              .map((line) => line.requisitionLineId)
              .filter((lineId) => !pending.lines!.some((sent) => sent.requisitionLineId === lineId))
          : [],
      ),
  );
  const [prices, setPrices] = useState<Record<number, string>>(() =>
    Object.fromEntries(
      (pending?.lines ?? []).map((line) => [line.requisitionLineId, format.numberInput(line.unitPrice)]),
    ),
  );
  const [errors, setErrors] = useState<{ supplier?: string; lines?: string; prices: Record<number, string> }>({
    prices: {},
  });

  // Once ordered, the requisition is closed: only a save still waiting for its answer (Retry) is left to show.
  if (!approved) return save.status === 'idle' ? null : <SaveBar save={save} />;

  function submit(event: FormEvent) {
    event.preventDefault();
    if (blocked || save.locked) return;
    const chosen = lines.filter((line) => !leftOut.has(line.requisitionLineId));
    const wrong: Record<number, string> = {};
    for (const line of chosen) {
      if (Number.isNaN(parseDecimal(prices[line.requisitionLineId] ?? ''))) {
        wrong[line.requisitionLineId] = t('shared:fields.number');
      }
    }
    const found = {
      supplier: supplierId ? undefined : t('shared:fields.required'),
      lines: chosen.length > 0 ? undefined : t('purchasing:requisitions.noLines'),
      prices: wrong,
    };
    setErrors(found);
    if (found.supplier || found.lines || Object.keys(wrong).length > 0) return;
    void save.save(
      saveRequest('post', '/api/purchase-requisitions/{requisitionId}/purchase-orders', {
        params: { path: { requisitionId } },
        body: {
          supplierId: Number(supplierId),
          expectedOn: expectedOn || null,
          lines: chosen.map((line) => ({
            requisitionLineId: line.requisitionLineId,
            unitPrice: parseDecimal(prices[line.requisitionLineId] ?? ''),
          })),
        },
      }),
    );
  }

  return (
    <Section
      title={t('purchasing:requisitions.orderTitle')}
      description={t('purchasing:requisitions.orderDescription')}
    >
      <form className="ui-stack" onSubmit={submit} noValidate>
        <fieldset disabled={save.locked} className="ui-form">
          <SelectField
            label={t('purchasing:fields.supplier')}
            value={supplierId}
            onChange={(event) => setSupplierId(event.target.value)}
            placeholder={t('purchasing:fields.chooseSupplier')}
            options={(suppliers.data?.items ?? [])
              .filter((supplier) => supplier.isActive)
              .map((supplier) => ({ value: String(supplier.supplierId), label: supplier.supplierName }))}
            error={errors.supplier ?? save.fieldErrors.supplierId}
          />
          <DateField
            label={t('purchasing:orders.fields.expectedOn')}
            value={expectedOn}
            onChange={(event) => setExpectedOn(event.target.value)}
            optional
            error={save.fieldErrors.expectedOn}
          />
        </fieldset>
        <fieldset disabled={save.locked} className="ui-stack">
          <legend>{t('purchasing:requisitions.orderLines')}</legend>
          {lines.map((line) => {
            const ticked = !leftOut.has(line.requisitionLineId);
            return (
              <div
                key={line.requisitionLineId}
                role="group"
                className="ui-row"
                aria-label={t('purchasing:lines.line', { number: line.lineNo })}
              >
                <CheckboxField
                  label={`${line.itemCode} – ${line.itemName} (${format.quantity(line.quantity)})`}
                  checked={ticked}
                  onChange={(event) =>
                    setLeftOut((previous) => {
                      const next = new Set(previous);
                      if (event.target.checked) next.delete(line.requisitionLineId);
                      else next.add(line.requisitionLineId);
                      return next;
                    })
                  }
                />
                {ticked && (
                  <NumberField
                    label={t('purchasing:orders.fields.unitPrice')}
                    value={prices[line.requisitionLineId] ?? ''}
                    onChange={(event) =>
                      setPrices((previous) => ({ ...previous, [line.requisitionLineId]: event.target.value }))
                    }
                    optional
                    error={errors.prices[line.requisitionLineId]}
                  />
                )}
              </div>
            );
          })}
        </fieldset>
        {errors.lines && <Message tone="danger">{errors.lines}</Message>}
        <SaveBar save={save}>
          <Button type="submit" variant="primary" disabled={save.locked || blocked}>
            {t('purchasing:requisitions.order')}
          </Button>
        </SaveBar>
      </form>
    </Section>
  );
}
