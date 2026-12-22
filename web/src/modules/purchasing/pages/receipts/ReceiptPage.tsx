import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { saveRequest, useSave, type TypedSaveRequest } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { parseDecimal, useFormat } from '@/shared/format';
import {
  Button,
  CheckboxField,
  DataTable,
  DateField,
  Dialog,
  Message,
  NumberField,
  PageHeader,
  QueryView,
  SaveBar,
  Section,
  SelectField,
  TextField,
  type Column,
} from '@/shared/ui';
import {
  purchasingKeys,
  stockKey,
  settled,
  useNames,
  useReceipt,
  useReceiptReport,
  type Receipt,
  type ReceiptLine,
  type ReceiptReportRow,
} from '../../common/queries';
import { psqlCommand, today } from '../../common/status';

/**
 * One goods receipt. Its ID is shown large, with the SQL report's rows for it and the psql command that returns the
 * same rows on the same database: the rehearsal's proof that the screen wrote to the database.
 */
export function ReceiptPage() {
  const id = Number(useParams().id);
  const receipt = useReceipt(id);
  return (
    <QueryView query={receipt}>
      {(details) => <ReceiptDetails details={details} blocked={!settled(receipt)} />}
    </QueryView>
  );
}

function ReceiptDetails({ details, blocked }: { details: Receipt; blocked: boolean }) {
  const { t } = useTranslation();
  const format = useFormat();
  const names = useNames();
  const canWrite = useCan('Write.Purchasing');

  const columns: Column<ReceiptLine>[] = [
    { key: 'lineNo', header: '#', align: 'end', cell: (row) => row.lineNo },
    { key: 'item', header: t('purchasing:lines.item'), cell: (row) => row.itemCode },
    {
      key: 'accepted',
      header: t('purchasing:receipts.fields.accepted'),
      align: 'end',
      cell: (row) => format.quantity(row.acceptedQuantity),
    },
    {
      key: 'rejected',
      header: t('purchasing:receipts.fields.rejected'),
      align: 'end',
      cell: (row) => format.quantity(row.rejectedQuantity),
    },
    { key: 'reason', header: t('purchasing:receipts.fields.rejectionReason'), cell: (row) => row.rejectionReason },
    { key: 'movement', header: t('purchasing:receipts.fields.movement'), align: 'end', cell: (row) => row.movementId },
    {
      key: 'billed',
      header: t('purchasing:receipts.fields.billed'),
      align: 'end',
      cell: (row) => format.quantity(row.billedQuantity),
    },
    {
      key: 'returned',
      header: t('purchasing:receipts.fields.returned'),
      align: 'end',
      cell: (row) => format.quantity(row.returnedQuantity),
    },
  ];

  return (
    <div className="ui-stack">
      <PageHeader
        title={t('purchasing:receipts.one', { id: details.receiptId, no: details.receiptNo })}
        description={t('purchasing:receipts.oneDescription', { order: details.orderNo })}
        back=".."
      />
      <dl className="ui-card ui-details">
        <dt>{t('purchasing:receipts.fields.id')}</dt>
        <dd>
          <strong data-testid="receipt-id">{details.receiptId}</strong>
        </dd>
        <dt>{t('purchasing:fields.order')}</dt>
        <dd>
          <Link to={`/purchasing/orders/${details.orderId}`}>{details.orderNo}</Link> ({details.orderStatusLabel})
        </dd>
        <dt>{t('purchasing:receipts.fields.deliveryNoteNo')}</dt>
        <dd>{details.deliveryNoteNo}</dd>
        <dt>{t('purchasing:receipts.fields.location')}</dt>
        <dd>{names.location(details.locationId)}</dd>
        <dt>{t('purchasing:receipts.fields.receivedOn')}</dt>
        <dd>{format.date(details.receivedOn)}</dd>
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
          rowKey={(row) => row.receiptLineId}
        />
      </Section>
      <SqlReport receiptId={details.receiptId} />
      {canWrite && (
        <ReturnForm
          receipt={details}
          blocked={blocked}
          open={details.lines.some((line) => line.acceptedQuantity > line.returnedQuantity)}
        />
      )}
    </div>
  );
}

/**
 * This receipt in the SQL report, read through the API, and the psql command that returns the same rows. Only the
 * columns that prove the posting, so the table fits: the order and what was billed are above it already.
 */
function SqlReport({ receiptId }: { receiptId: number }) {
  const { t } = useTranslation();
  const format = useFormat();
  const report = useReceiptReport(receiptId);
  const columns: Column<ReceiptReportRow>[] = [
    { key: 'id', header: t('purchasing:receipts.fields.id'), align: 'end', cell: (row) => row.receiptId },
    { key: 'no', header: t('purchasing:receipts.fields.no'), nowrap: true, cell: (row) => row.receiptNo },
    { key: 'lineNo', header: '#', align: 'end', cell: (row) => row.lineNo },
    { key: 'item', header: t('purchasing:lines.item'), nowrap: true, cell: (row) => row.itemCode },
    {
      key: 'accepted',
      header: t('purchasing:receipts.fields.accepted'),
      align: 'end',
      cell: (row) => format.quantity(row.acceptedQuantity),
    },
    {
      key: 'rejected',
      header: t('purchasing:receipts.fields.rejected'),
      align: 'end',
      cell: (row) => format.quantity(row.rejectedQuantity),
    },
    { key: 'movement', header: t('purchasing:receipts.fields.movement'), align: 'end', cell: (row) => row.movementId },
    {
      key: 'posted',
      header: t('purchasing:receipts.fields.stockPosted'),
      align: 'end',
      cell: (row) => format.quantity(row.stockQuantityPosted),
    },
    {
      key: 'returned',
      header: t('purchasing:receipts.fields.returned'),
      align: 'end',
      cell: (row) => format.quantity(row.returnedQuantity),
    },
  ];
  return (
    <Section title={t('purchasing:receipts.sqlTitle')} description={t('purchasing:receipts.sqlDescription')}>
      <QueryView query={report} isEmpty={(rows) => rows.length === 0} empty={t('purchasing:receipts.sqlEmpty')}>
        {(rows) => (
          <DataTable
            caption={t('purchasing:receipts.sqlTitle')}
            columns={columns}
            rows={rows}
            rowKey={(row) => row.lineNo}
          />
        )}
      </QueryView>
      <p>{t('purchasing:receipts.sqlCommand')}</p>
      <pre className="ui-card">
        <code>{psqlCommand(receiptId)}</code>
      </pre>
    </Section>
  );
}

/** Sends accepted goods of one receipt line back to the supplier; they leave stock. */
function ReturnForm({ receipt, open, blocked }: { receipt: Receipt; open: boolean; blocked: boolean }) {
  const { t } = useTranslation();
  const format = useFormat();
  const navigate = useNavigate();
  const save = useSave({
    id: `purchasing.receipt.${receipt.receiptId}.return`,
    refresh: [purchasingKeys.all, stockKey],
    onSaved: (created: { returnId: number }) => void navigate(`/purchasing/returns/${created.returnId}`),
  });
  const pendingLine = (save.pending?.params?.path as { lineId?: number } | undefined)?.lineId;
  const pending = save.pending?.body as
    { quantity: number; reason: string; replacementExpected: boolean; returnedOn?: string } | undefined;
  const [lineId, setLineId] = useState(pendingLine ? String(pendingLine) : '');
  const [quantity, setQuantity] = useState(pending ? format.numberInput(pending.quantity) : '');
  const [reason, setReason] = useState(pending?.reason ?? '');
  const [returnedOn, setReturnedOn] = useState(pending?.returnedOn ?? today());
  const [replacement, setReplacement] = useState(pending?.replacementExpected ?? false);
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [confirming, setConfirming] = useState<{
    request: TypedSaveRequest<{ returnId: number }>;
    receipt: Receipt;
  } | null>(null);

  // Nothing left to return: only a save still waiting for its answer (Retry) is left to show.
  if (!open) return save.status === 'idle' ? null : <SaveBar save={save} />;

  function submit(event: FormEvent) {
    event.preventDefault();
    if (blocked || save.locked) return;
    const found: Record<string, string> = {};
    const amount = parseDecimal(quantity);
    if (!lineId) found.lineId = t('shared:fields.required');
    if (amount === null) found.quantity = t('shared:fields.required');
    else if (Number.isNaN(amount)) found.quantity = t('shared:fields.number');
    if (!reason.trim()) found.reason = t('shared:fields.required');
    setErrors(found);
    if (Object.keys(found).length > 0) return;
    setConfirming({
      receipt,
      request: saveRequest('post', '/api/goods-receipts/{receiptId}/lines/{lineId}/returns', {
        params: { path: { receiptId: receipt.receiptId, lineId: Number(lineId) } },
        body: { quantity: amount!, reason: reason.trim(), replacementExpected: replacement, returnedOn },
      }),
    });
  }

  return (
    <Section title={t('purchasing:returns.newTitle')} description={t('purchasing:returns.newDescription')}>
      <form className="ui-stack" onSubmit={submit} noValidate>
        <fieldset disabled={save.locked} className="ui-form">
          <SelectField
            label={t('purchasing:returns.fields.receiptLine')}
            value={lineId}
            onChange={(event) => setLineId(event.target.value)}
            placeholder={t('purchasing:returns.chooseLine')}
            options={receipt.lines
              .filter((line) => line.acceptedQuantity > line.returnedQuantity)
              .map((line) => ({
                value: String(line.receiptLineId),
                label: t('purchasing:returns.lineOption', {
                  lineNo: line.lineNo,
                  item: line.itemCode,
                  left: format.quantity(line.acceptedQuantity - line.returnedQuantity),
                }),
              }))}
            error={errors.lineId}
          />
          <NumberField
            label={t('purchasing:lines.quantity')}
            value={quantity}
            onChange={(event) => setQuantity(event.target.value)}
            error={errors.quantity ?? save.fieldErrors.quantity}
          />
          <TextField
            label={t('purchasing:returns.fields.reason')}
            value={reason}
            onChange={(event) => setReason(event.target.value)}
            maxLength={1000}
            error={errors.reason ?? save.fieldErrors.reason}
          />
          <DateField
            label={t('purchasing:returns.fields.returnedOn')}
            value={returnedOn}
            onChange={(event) => setReturnedOn(event.target.value)}
            error={save.fieldErrors.returnedOn}
          />
          <CheckboxField
            label={t('purchasing:returns.fields.replacementExpected')}
            checked={replacement}
            onChange={(event) => setReplacement(event.target.checked)}
          />
        </fieldset>
        <SaveBar save={save}>
          <Button type="submit" variant="danger" disabled={save.locked || blocked}>
            {t('purchasing:returns.create')}
          </Button>
        </SaveBar>
      </form>
      {confirming && (
        <Dialog
          title={t('purchasing:returns.confirmTitle', { no: receipt.receiptNo })}
          onClose={() => setConfirming(null)}
          actions={
            <>
              <Button onClick={() => setConfirming(null)}>{t('shared:actions.cancel')}</Button>
              <Button
                variant="danger"
                disabled={blocked || save.locked || confirming.receipt !== receipt}
                onClick={() => {
                  if (blocked || save.locked || confirming.receipt !== receipt) return;
                  const request = confirming.request;
                  setConfirming(null);
                  void save.save(request);
                }}
              >
                {t('purchasing:returns.create')}
              </Button>
            </>
          }
        >
          {t('purchasing:returns.confirmMessage')}
          {!blocked && confirming.receipt !== receipt && (
            <Message tone="warning">{t('purchasing:reviewChanged')}</Message>
          )}
        </Dialog>
      )}
    </Section>
  );
}
