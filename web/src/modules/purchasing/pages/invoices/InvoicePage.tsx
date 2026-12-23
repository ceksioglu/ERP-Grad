import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { parseDecimal, useFormat } from '@/shared/format';
import {
  Button,
  CheckboxField,
  DataTable,
  DateField,
  LinkButton,
  Message,
  NumberField,
  PageHeader,
  QueryView,
  SaveBar,
  Section,
  StatusBadge,
  TextField,
  type Column,
} from '@/shared/ui';
import { Action } from '../../common/Action';
import {
  purchasingKeys,
  settled,
  useCreditNotes,
  useInvoice,
  useNames,
  useReturns,
  useThreeWayMatch,
  type CreditNote,
  type Invoice,
  type MatchLine,
} from '../../common/queries';
import { statusTone, today } from '../../common/status';

type Line = Invoice['lines'][number];

/** One supplier invoice: its totals and lines, the three-way match, approval, credit notes and paying it. */
export function InvoicePage() {
  const id = Number(useParams().id);
  const invoice = useInvoice(id);
  return (
    <QueryView query={invoice}>
      {(details) => <InvoiceDetails details={details} blocked={!settled(invoice)} />}
    </QueryView>
  );
}

function InvoiceDetails({ details, blocked }: { details: Invoice; blocked: boolean }) {
  const { t } = useTranslation();
  const format = useFormat();
  const names = useNames();
  const canWrite = useCan('Write.Purchasing');
  const id = details.invoiceId;
  const no = details.invoiceNo;
  const action = useSave({ id: `purchasing.invoice.${id}.action`, refresh: [purchasingKeys.all] });
  const path = { params: { path: { id } } };
  const money = (value: number | null | undefined) => format.money(value, details.currencyCode);
  const status = details.status;

  const columns: Column<Line>[] = [
    { key: 'lineNo', header: '#', align: 'end', cell: (row) => row.lineNo },
    { key: 'item', header: t('purchasing:lines.item'), cell: (row) => row.itemCode },
    {
      key: 'quantity',
      header: t('purchasing:lines.quantity'),
      align: 'end',
      cell: (row) => format.quantity(row.quantity),
    },
    {
      key: 'price',
      header: t('purchasing:orders.fields.unitPrice'),
      align: 'end',
      cell: (row) => money(row.unitPrice),
    },
    {
      key: 'rate',
      header: t('purchasing:invoices.fields.taxRate'),
      align: 'end',
      cell: (row) => format.quantity(row.taxRate),
    },
    { key: 'net', header: t('purchasing:orders.fields.netAmount'), align: 'end', cell: (row) => money(row.netAmount) },
    { key: 'tax', header: t('purchasing:invoices.fields.tax'), align: 'end', cell: (row) => money(row.taxAmount) },
  ];

  const actions = canWrite && (
    <>
      {status === 'APPROVED' && details.balanceDue > 0 && (
        <LinkButton to={`/purchasing/payments/new?invoiceId=${id}`} variant="primary">
          {t('purchasing:invoices.pay')}
        </LinkButton>
      )}
      {status === 'RECEIVED' && (
        <Action
          save={action}
          blocked={blocked}
          variant="primary"
          title={t('purchasing:invoices.approveTitle', { no })}
          message={t('purchasing:invoices.approveMessage')}
          request={() => saveRequest('post', '/api/supplier-invoices/{id}/approve', path)}
        >
          {t('purchasing:actions.approve')}
        </Action>
      )}
      {(status === 'RECEIVED' || status === 'APPROVED') && (
        <Action
          save={action}
          blocked={blocked}
          title={t('purchasing:invoices.disputeTitle', { no })}
          message={t('purchasing:invoices.disputeMessage')}
          request={() => saveRequest('post', '/api/supplier-invoices/{id}/dispute', path)}
        >
          {t('purchasing:invoices.dispute')}
        </Action>
      )}
      {status === 'DISPUTED' && (
        <Action
          save={action}
          blocked={blocked}
          title={t('purchasing:invoices.resolveTitle', { no })}
          message={t('purchasing:invoices.resolveMessage')}
          request={() => saveRequest('post', '/api/supplier-invoices/{id}/resolve', path)}
        >
          {t('purchasing:invoices.resolve')}
        </Action>
      )}
      {status !== 'CANCELLED' &&
        details.paidAmount === 0 &&
        details.creditedAmount === 0 &&
        details.refundedAmount === 0 && (
          <Action
            save={action}
            blocked={blocked}
            variant="danger"
            title={t('purchasing:invoices.cancelTitle', { no })}
            message={t('purchasing:invoices.cancelMessage')}
            request={() => saveRequest('post', '/api/supplier-invoices/{id}/cancel', path)}
          >
            {t('purchasing:actions.cancel')}
          </Action>
        )}
    </>
  );

  return (
    <div className="ui-stack">
      <PageHeader
        title={t('purchasing:invoices.one', { no })}
        description={<StatusBadge label={details.statusLabel ?? status} tone={statusTone(status)} />}
        back=".."
        actions={actions}
      />
      {action.status !== 'idle' && <SaveBar save={action} />}
      <dl className="ui-card ui-details">
        <dt>{t('purchasing:fields.supplier')}</dt>
        <dd>{names.supplier(details.supplierId)}</dd>
        <dt>{t('purchasing:fields.order')}</dt>
        <dd>
          <Link to={`/purchasing/orders/${details.orderId}`}>{details.orderNo}</Link>
        </dd>
        <dt>{t('purchasing:invoices.fields.issuedOn')}</dt>
        <dd>{format.date(details.issuedOn)}</dd>
        <dt>{t('purchasing:invoices.fields.dueOn')}</dt>
        <dd>{format.date(details.dueOn)}</dd>
        <dt>{t('purchasing:invoices.fields.subtotal')}</dt>
        <dd>{money(details.subtotalAmount)}</dd>
        <dt>{t('purchasing:invoices.fields.tax')}</dt>
        <dd>{money(details.taxAmount)}</dd>
        <dt>{t('purchasing:invoices.fields.total')}</dt>
        <dd>{money(details.totalAmount)}</dd>
        <dt>{t('purchasing:invoices.fields.paid')}</dt>
        <dd>{money(details.paidAmount)}</dd>
        <dt>{t('purchasing:invoices.fields.credited')}</dt>
        <dd>{money(details.creditedAmount)}</dd>
        <dt>{t('purchasing:invoices.fields.refunded')}</dt>
        <dd>{money(details.refundedAmount)}</dd>
        <dt>{t('purchasing:invoices.fields.balanceDue')}</dt>
        <dd>
          <strong>{money(details.balanceDue)}</strong>
        </dd>
      </dl>
      <Section title={t('purchasing:lines.title')}>
        <DataTable
          caption={t('purchasing:lines.title')}
          columns={columns}
          rows={details.lines}
          rowKey={(row) => row.invoiceLineId}
        />
      </Section>
      <Match invoiceId={id} currency={details.currencyCode} />
      <CreditNotes invoice={details} canWrite={canWrite} blocked={blocked} />
    </div>
  );
}

/** The three-way match: each invoice line against its order line and receipt line. */
function Match({ invoiceId, currency }: { invoiceId: number; currency: string }) {
  const { t } = useTranslation();
  const format = useFormat();
  const match = useThreeWayMatch(invoiceId);
  const money = (value: number) => format.money(value, currency);
  const columns: Column<MatchLine>[] = [
    { key: 'lineNo', header: '#', align: 'end', cell: (row) => row.lineNo },
    { key: 'item', header: t('purchasing:lines.item'), cell: (row) => row.itemCode },
    {
      key: 'ordered',
      header: t('purchasing:match.ordered'),
      align: 'end',
      cell: (row) => format.quantity(row.orderedQuantity),
    },
    {
      key: 'accepted',
      header: t('purchasing:match.accepted'),
      align: 'end',
      cell: (row) => format.quantity(row.acceptedQuantity),
    },
    {
      key: 'invoiced',
      header: t('purchasing:match.invoiced'),
      align: 'end',
      cell: (row) => format.quantity(row.invoiceQuantity),
    },
    { key: 'orderPrice', header: t('purchasing:match.orderPrice'), align: 'end', cell: (row) => money(row.orderPrice) },
    {
      key: 'invoicePrice',
      header: t('purchasing:match.invoicePrice'),
      align: 'end',
      cell: (row) => money(row.invoicePrice),
    },
    {
      key: 'quantityVariance',
      header: t('purchasing:match.quantityVariance'),
      align: 'end',
      cell: (row) => format.quantity(row.quantityVariance),
    },
    {
      key: 'priceVariance',
      header: t('purchasing:match.priceVariance'),
      align: 'end',
      cell: (row) => money(row.priceVariance),
    },
    {
      key: 'matched',
      header: t('purchasing:match.result'),
      cell: (row) => (
        <StatusBadge
          label={t(`purchasing:match.${row.matched ? 'matched' : 'notMatched'}`)}
          tone={row.matched ? 'success' : 'danger'}
        />
      ),
    },
  ];
  return (
    <Section title={t('purchasing:match.title')} description={t('purchasing:match.description')}>
      <QueryView query={match} isEmpty={(found) => found.lines.length === 0} empty={t('purchasing:match.empty')}>
        {(found) => (
          <div className="ui-stack">
            <div>
              <StatusBadge
                label={t(`purchasing:match.${found.matched ? 'allMatched' : 'notAllMatched'}`)}
                tone={found.matched ? 'success' : 'danger'}
              />
            </div>
            {found.priceCreditedAmount > 0 && (
              <p>
                {t('purchasing:match.priceCredited', {
                  amount: money(found.priceCreditedAmount),
                  tax: money(found.priceCreditedTax),
                })}
              </p>
            )}
            <DataTable
              caption={t('purchasing:match.title')}
              columns={columns}
              rows={found.lines}
              rowKey={(row) => row.invoiceLineId}
            />
          </div>
        )}
      </QueryView>
    </Section>
  );
}

/** The supplier's credit notes on this invoice, reversing one, and recording a new one, optionally for returns. */
function CreditNotes({ invoice, canWrite, blocked }: { invoice: Invoice; canWrite: boolean; blocked: boolean }) {
  const { t } = useTranslation();
  const format = useFormat();
  const notes = useCreditNotes(invoice.invoiceId);
  const reverse = useSave({
    id: `purchasing.invoice.${invoice.invoiceId}.credit-note-reverse`,
    refresh: [purchasingKeys.all],
  });
  const money = (value: number) => format.money(value, invoice.currencyCode);

  const columns: Column<CreditNote>[] = [
    { key: 'no', header: t('purchasing:creditNotes.fields.no'), nowrap: true, cell: (row) => row.creditNoteNo },
    {
      key: 'on',
      header: t('purchasing:creditNotes.fields.issuedOn'),
      nowrap: true,
      cell: (row) => format.date(row.issuedOn),
    },
    { key: 'reason', header: t('purchasing:creditNotes.fields.reason'), cell: (row) => row.reason },
    {
      key: 'total',
      header: t('purchasing:invoices.fields.total'),
      align: 'end',
      cell: (row) => money(row.totalAmount),
    },
    {
      key: 'returns',
      header: t('purchasing:creditNotes.fields.returns'),
      cell: (row) => row.returnIds.map((id) => t('purchasing:returns.one', { id })).join(', '),
    },
    {
      key: 'actions',
      header: '',
      cell: (row) =>
        canWrite &&
        row.reversesCreditNoteId === null &&
        row.reversedByCreditNoteId === null && (
          <Action
            save={reverse}
            blocked={blocked || !settled(notes)}
            variant="danger"
            title={t('purchasing:creditNotes.reverseTitle', { no: row.creditNoteNo })}
            message={t('purchasing:creditNotes.reverseMessage')}
            request={() =>
              saveRequest('post', '/api/supplier-invoices/{id}/credit-notes/{creditNoteId}/reverse', {
                params: { path: { id: invoice.invoiceId, creditNoteId: row.creditNoteId } },
              })
            }
          >
            {t('purchasing:creditNotes.reverse')}
          </Action>
        ),
    },
  ];

  return (
    <Section title={t('purchasing:creditNotes.title')}>
      <div className="ui-stack">
        {reverse.status !== 'idle' && <SaveBar save={reverse} />}
        <QueryView query={notes} isEmpty={(found) => found.length === 0} empty={t('purchasing:creditNotes.empty')}>
          {(found) => (
            <DataTable
              caption={t('purchasing:creditNotes.title')}
              columns={columns}
              rows={found}
              rowKey={(row) => row.creditNoteId}
            />
          )}
        </QueryView>
        {canWrite && <NewCreditNote invoice={invoice} open={invoice.status !== 'CANCELLED'} blocked={blocked} />}
      </div>
    </Section>
  );
}

function NewCreditNote({ invoice, open: invoiceOpen, blocked }: { invoice: Invoice; open: boolean; blocked: boolean }) {
  const { t } = useTranslation();
  const format = useFormat();
  const returns = useReturns({ orderId: invoice.orderId, page: 1, pageSize: 200 });
  const save = useSave({
    id: `purchasing.invoice.${invoice.invoiceId}.credit-note`,
    refresh: [purchasingKeys.all],
    // A fresh form after a save, so a second click can't record the same note again.
    onSaved: () => {
      setCreditNoteNo('');
      setReason('');
      setSubtotal('');
      setTax('');
      setReturnIds([]);
    },
  });
  const pending = save.pending?.body as
    | {
        creditNoteNo: string;
        issuedOn: string;
        reason: string;
        subtotalAmount: number;
        taxAmount: number;
        returnIds?: number[];
      }
    | undefined;
  const [creditNoteNo, setCreditNoteNo] = useState(pending?.creditNoteNo ?? '');
  const [issuedOn, setIssuedOn] = useState(pending?.issuedOn ?? today());
  const [reason, setReason] = useState(pending?.reason ?? '');
  const [subtotal, setSubtotal] = useState(pending ? format.numberInput(pending.subtotalAmount) : '');
  const [tax, setTax] = useState(pending ? format.numberInput(pending.taxAmount) : '');
  const [returnIds, setReturnIds] = useState<number[]>(pending?.returnIds ?? []);
  const [errors, setErrors] = useState<Record<string, string>>({});
  const open = (returns.data?.items ?? []).filter((found) => found.creditNoteId === null);
  const staleReturns = settled(returns) && returnIds.some((id) => !open.some((row) => row.returnId === id));
  const ready = !blocked && (returnIds.length === 0 || (settled(returns) && !staleReturns));
  if (!invoiceOpen) return save.status === 'idle' ? null : <SaveBar save={save} />;

  function submit(event: FormEvent) {
    event.preventDefault();
    if (!ready || save.locked) return;
    const found: Record<string, string> = {};
    const subtotalAmount = parseDecimal(subtotal);
    const taxAmount = parseDecimal(tax);
    if (!creditNoteNo.trim()) found.creditNoteNo = t('shared:fields.required');
    if (!reason.trim()) found.reason = t('shared:fields.required');
    if (subtotalAmount === null) found.subtotal = t('shared:fields.required');
    else if (Number.isNaN(subtotalAmount)) found.subtotal = t('shared:fields.number');
    if (taxAmount !== null && Number.isNaN(taxAmount)) found.tax = t('shared:fields.number');
    setErrors(found);
    if (Object.keys(found).length > 0) return;
    void save.save(
      saveRequest('post', '/api/supplier-invoices/{id}/credit-notes', {
        params: { path: { id: invoice.invoiceId } },
        body: {
          creditNoteNo: creditNoteNo.trim(),
          issuedOn,
          reason: reason.trim(),
          subtotalAmount: subtotalAmount!,
          taxAmount: taxAmount ?? 0,
          returnIds,
        },
      }),
    );
  }

  const api = save.fieldErrors;
  return (
    <form className="ui-card ui-stack" onSubmit={submit} noValidate>
      <h3>{t('purchasing:creditNotes.new')}</h3>
      <fieldset disabled={save.locked} className="ui-form">
        <TextField
          label={t('purchasing:creditNotes.fields.no')}
          value={creditNoteNo}
          onChange={(event) => setCreditNoteNo(event.target.value)}
          maxLength={50}
          error={errors.creditNoteNo ?? api.creditNoteNo}
        />
        <DateField
          label={t('purchasing:creditNotes.fields.issuedOn')}
          value={issuedOn}
          onChange={(event) => setIssuedOn(event.target.value)}
          error={api.issuedOn}
        />
        <TextField
          label={t('purchasing:creditNotes.fields.reason')}
          value={reason}
          onChange={(event) => setReason(event.target.value)}
          error={errors.reason ?? api.reason}
        />
        <NumberField
          label={t('purchasing:invoices.fields.subtotal')}
          value={subtotal}
          onChange={(event) => setSubtotal(event.target.value)}
          error={errors.subtotal ?? api.subtotalAmount}
        />
        <NumberField
          label={t('purchasing:invoices.fields.tax')}
          value={tax}
          onChange={(event) => setTax(event.target.value)}
          optional
          error={errors.tax ?? api.taxAmount}
        />
        {open.map((found) => (
          <CheckboxField
            key={found.returnId}
            label={t('purchasing:creditNotes.settlesReturn', {
              id: found.returnId,
              quantity: format.quantity(found.quantity),
              reason: found.reason,
            })}
            checked={returnIds.includes(found.returnId)}
            onChange={(event) =>
              setReturnIds((previous) =>
                event.target.checked ? [...previous, found.returnId] : previous.filter((id) => id !== found.returnId),
              )
            }
          />
        ))}
      </fieldset>
      {staleReturns && !save.locked && (
        <Message
          tone="warning"
          action={
            <Button
              onClick={() =>
                setReturnIds((previous) => previous.filter((id) => open.some((row) => row.returnId === id)))
              }
            >
              {t('purchasing:reviewReturns')}
            </Button>
          }
        >
          {t('purchasing:returnsChanged')}
        </Message>
      )}
      <SaveBar save={save}>
        <Button type="submit" variant="primary" disabled={save.locked || !ready}>
          {t('purchasing:creditNotes.create')}
        </Button>
      </SaveBar>
    </form>
  );
}
