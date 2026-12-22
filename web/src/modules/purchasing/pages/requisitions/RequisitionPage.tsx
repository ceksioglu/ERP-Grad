import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { useNavigate, useParams } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import {
  Button,
  DataTable,
  DateField,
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
        <OrderFromRequisition requisitionId={id} approved={details.status === 'APPROVED'} blocked={blocked} />
      )}
    </div>
  );
}

/** Orders every line of an approved requisition from one supplier, at its prices; the requisition closes. */
function OrderFromRequisition({
  requisitionId,
  approved,
  blocked,
}: {
  requisitionId: number;
  approved: boolean;
  blocked: boolean;
}) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const suppliers = useSuppliers();
  const save = useSave({
    id: `purchasing.requisition.${requisitionId}.order`,
    refresh: [purchasingKeys.all],
    onSaved: (order: { orderId: number }) => void navigate(`/purchasing/orders/${order.orderId}`),
  });
  const pending = save.pending?.body as { supplierId?: number; expectedOn?: string } | undefined;
  const [supplierId, setSupplierId] = useState(pending?.supplierId ? String(pending.supplierId) : '');
  const [expectedOn, setExpectedOn] = useState(pending?.expectedOn ?? '');
  const [error, setError] = useState<string>();

  // Once ordered, the requisition is closed: only a save still waiting for its answer (Retry) is left to show.
  if (!approved) return save.status === 'idle' ? null : <SaveBar save={save} />;

  function submit(event: FormEvent) {
    event.preventDefault();
    if (blocked || save.locked) return;
    if (!supplierId) return setError(t('shared:fields.required'));
    setError(undefined);
    void save.save(
      saveRequest('post', '/api/purchase-requisitions/{requisitionId}/purchase-orders', {
        params: { path: { requisitionId } },
        body: { supplierId: Number(supplierId), expectedOn: expectedOn || null },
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
            error={error ?? save.fieldErrors.supplierId}
          />
          <DateField
            label={t('purchasing:orders.fields.expectedOn')}
            value={expectedOn}
            onChange={(event) => setExpectedOn(event.target.value)}
            optional
            error={save.fieldErrors.expectedOn}
          />
        </fieldset>
        <SaveBar save={save}>
          <Button type="submit" variant="primary" disabled={save.locked || blocked}>
            {t('purchasing:requisitions.order')}
          </Button>
        </SaveBar>
      </form>
    </Section>
  );
}
