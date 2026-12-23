import { useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { useFormat } from '@/shared/format';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import {
  Button,
  DataTable,
  Dialog,
  QueryView,
  SaveBar,
  Section,
  StatusBadge,
  TextField,
  type Column,
} from '@/shared/ui';
import { apiToday, type Invoice } from '../invoices/values';
import { ItemName, ItemQuantity } from '../orders/names';
import { orderKeys } from '../orders/queries';
import type { Order } from '../orders/values';
import { useLocations } from '../shipments/queries';
import { useCreditNotes, useReturnedUnits } from './queries';
import type { CreditNote } from './values';

/** What the customer was credited on this invoice, with the goods that came back. Not there while there's nothing. */
export function CreditNotes({
  invoice,
  order,
  reloading,
}: {
  invoice: Invoice;
  order: Order | undefined;
  reloading: boolean;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const notes = useCreditNotes(invoice.orderId, invoice.invoiceId);
  const canWrite = useCan('Write.Sales');
  const [selected, setSelected] = useState<number | null>(null);
  const reversal = useSave({
    id: `sales.invoice.${invoice.invoiceId}.credit-reversal`,
    refresh: [orderKeys.one(invoice.orderId), orderKeys.lists(), ['sales', 'weekly-report']],
    onSaved: () => setSelected(null),
  });
  const [issuing, setIssuing] = useState(false);
  const issue = useSave({
    id: `sales.invoice.${invoice.invoiceId}.financial-credit`,
    refresh: [orderKeys.one(invoice.orderId), orderKeys.lists(), ['sales', 'weekly-report']],
    onSaved: () => setIssuing(false),
  });
  const rows = notes.data ?? [];
  const today = apiToday(order);

  const reversed = new Set(rows.flatMap((row) => (row.reversesCreditNoteId == null ? [] : [row.reversesCreditNoteId])));
  const pendingId = Number(reversal.pending?.params?.path?.creditNoteId);
  const target = rows.find((row) => row.creditNoteId === (selected ?? pendingId));
  const canReverse = (row: CreditNote) =>
    invoice.status === 'ISSUED' &&
    row.returns.length === 0 &&
    row.reversesCreditNoteId == null &&
    !reversed.has(row.creditNoteId) &&
    Math.round(invoice.refundedAmount * 100) <=
      Math.max(
        0,
        Math.round(invoice.paidAmount * 100) +
          Math.round(invoice.creditedAmount * 100) -
          Math.round(row.subtotalAmount * 100) -
          Math.round(row.taxAmount * 100) -
          Math.round(invoice.totalAmount * 100),
      );

  // A financial credit uses the exact remaining line-total caps, not a rounded proportional split of the gross.
  // Refuse to show the action while either API read could be stale or the note history does not reconcile.
  const cents = (amount: number) => Math.round(amount * 100);
  const live = rows.filter((row) => row.reversesCreditNoteId == null && !reversed.has(row.creditNoteId));
  const creditedNet = live.reduce((total, row) => total + cents(row.subtotalAmount), 0);
  const creditedTax = live.reduce((total, row) => total + cents(row.taxAmount), 0);
  const net = cents(invoice.subtotalAmount) - creditedNet;
  const tax = cents(invoice.taxAmount) - creditedTax;
  const canIssue =
    canWrite &&
    !reloading &&
    invoice.status === 'ISSUED' &&
    today != null &&
    notes.isSuccess &&
    notes.fetchStatus === 'idle' &&
    net >= 0 &&
    tax >= 0 &&
    net + tax > 0 &&
    creditedNet + creditedTax === cents(invoice.creditedAmount);
  const issuingDialog = canWrite && (issuing || issue.pending != null);
  // Pending saves stay reachable after a reload even if the server already applied them.
  if (
    !canIssue &&
    !issuingDialog &&
    !reversal.pending &&
    (notes.isSuccess ? rows.length === 0 : notes.isPending && invoice.creditedAmount === 0)
  )
    return null;

  const columns: Column<CreditNote>[] = [
    {
      key: 'number',
      header: t('sales:returns.number'),
      nowrap: true,
      cell: (row) => (
        <>
          {row.creditNoteNo}{' '}
          {row.reversesCreditNoteId != null ? (
            <StatusBadge
              tone="neutral"
              label={t('sales:returns.reversalOf', {
                number:
                  rows.find((x) => x.creditNoteId === row.reversesCreditNoteId)?.creditNoteNo ??
                  `#${row.reversesCreditNoteId}`,
              })}
            />
          ) : (
            reversed.has(row.creditNoteId) && <StatusBadge tone="neutral" label={t('sales:returns.reversed')} />
          )}
        </>
      ),
    },
    { key: 'date', header: t('sales:returns.date'), nowrap: true, cell: (row) => format.date(row.issuedOn) },
    { key: 'reason', header: t('sales:returns.reason'), cell: (row) => row.reason },
    {
      key: 'goods',
      header: t('sales:returns.goods'),
      cell: (row) =>
        row.returns.length === 0
          ? t('sales:returns.noGoods')
          : row.returns.map((back) => <Returned key={back.returnId} back={back} invoice={invoice} order={order} />),
    },
    {
      key: 'subtotal',
      header: t('sales:invoices.subtotal'),
      align: 'end',
      cell: (row) => format.money(row.subtotalAmount, row.currencyCode),
    },
    {
      key: 'tax',
      header: t('sales:invoices.tax'),
      align: 'end',
      cell: (row) => format.money(row.taxAmount, row.currencyCode),
    },
    ...(canWrite && rows.some(canReverse)
      ? [
          {
            key: 'actions',
            header: <span className="visually-hidden">{t('sales:payments.actions')}</span>,
            cell: (row: CreditNote) =>
              canReverse(row) && (
                <Button
                  variant="ghost"
                  disabled={reloading || reversal.locked || issue.locked || notes.fetchStatus !== 'idle'}
                  onClick={() => {
                    reversal.reset();
                    setSelected(row.creditNoteId);
                  }}
                >
                  {t('sales:returns.reverseCredit')}
                </Button>
              ),
          },
        ]
      : []),
  ];
  return (
    <Section
      title={t('sales:returns.creditNotes')}
      actions={
        canIssue && (
          <Button
            disabled={issue.locked || reversal.locked}
            onClick={() => {
              issue.reset();
              setIssuing(true);
            }}
          >
            {t('sales:returns.issueFinancial')}
          </Button>
        )
      }
    >
      {issuingDialog && (
        <FinancialCreditForm
          key={invoice.invoiceId}
          allowed={canIssue}
          locked={issue.locked}
          initial={issue.pending?.body as FinancialCredit | undefined}
          subtotalAmount={net / 100}
          taxAmount={tax / 100}
          currency={invoice.currencyCode}
          onClose={() => {
            setIssuing(false);
            issue.reset();
          }}
          feedback={<SaveBar save={issue} />}
          onSubmit={(body) => {
            if (canIssue && today != null)
              void issue.save(
                saveRequest('post', '/api/sales-orders/{orderId}/invoices/{invoiceId}/credit-notes', {
                  params: { path: { orderId: invoice.orderId, invoiceId: invoice.invoiceId } },
                  body: { ...body, issuedOn: today, subtotalAmount: net / 100, taxAmount: tax / 100 },
                }),
              );
          }}
        />
      )}
      {canWrite && !issuingDialog && issue.status !== 'idle' && <SaveBar save={issue} />}
      <QueryView query={notes}>
        {(rows) => (
          <DataTable
            caption={t('sales:returns.creditNotes')}
            columns={columns}
            rows={rows}
            rowKey={(row) => row.creditNoteId}
          />
        )}
      </QueryView>
      {canWrite && reversal.pending && !target && <SaveBar save={reversal} />}
      {canWrite && !target && !reversal.pending && reversal.status !== 'idle' && <SaveBar save={reversal} />}
      {canWrite && target && (
        <ReverseCreditForm
          key={target.creditNoteId}
          note={target}
          locked={reversal.locked}
          initial={reversal.pending?.body as { creditNoteNo?: string; reason?: string } | undefined}
          onClose={() => {
            setSelected(null);
            reversal.reset();
          }}
          error={<SaveBar save={reversal} />}
          onSubmit={(body) =>
            void reversal.save(
              saveRequest(
                'post',
                '/api/sales-orders/{orderId}/invoices/{invoiceId}/credit-notes/{creditNoteId}/reversal',
                {
                  params: {
                    path: { orderId: invoice.orderId, invoiceId: invoice.invoiceId, creditNoteId: target.creditNoteId },
                  },
                  body,
                },
              ),
            )
          }
        />
      )}
    </Section>
  );
}

type FinancialCredit = { creditNoteNo: string; reason: string; subtotalAmount: number; taxAmount: number };

function FinancialCreditForm({
  allowed,
  locked,
  initial,
  subtotalAmount,
  taxAmount,
  currency,
  onClose,
  onSubmit,
  feedback,
}: {
  allowed: boolean;
  locked: boolean;
  initial?: FinancialCredit;
  subtotalAmount: number;
  taxAmount: number;
  currency: string;
  onClose: () => void;
  onSubmit: (body: Pick<FinancialCredit, 'creditNoteNo' | 'reason'>) => void;
  feedback: ReactNode;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const [creditNoteNo, setNumber] = useState(initial?.creditNoteNo ?? '');
  const [reason, setReason] = useState(initial?.reason ?? '');
  const [quoted] = useState(() => ({
    subtotalAmount: initial?.subtotalAmount ?? subtotalAmount,
    taxAmount: initial?.taxAmount ?? taxAmount,
  }));
  const changed = !locked && (quoted.subtotalAmount !== subtotalAmount || quoted.taxAmount !== taxAmount);
  const blocked = locked || !allowed || changed;
  function submit(event: React.FormEvent) {
    event.preventDefault();
    if (!blocked && creditNoteNo.trim() && reason.trim())
      onSubmit({ creditNoteNo: creditNoteNo.trim(), reason: reason.trim() });
  }
  return (
    <Dialog
      title={t('sales:returns.issueFinancial')}
      onClose={() => !locked && onClose()}
      actions={
        <>
          <Button disabled={locked} onClick={onClose}>
            {t('shared:actions.cancel')}
          </Button>
          <Button
            type="submit"
            form="financial-customer-credit-note"
            variant="danger"
            disabled={blocked || !creditNoteNo.trim() || !reason.trim()}
          >
            {t('sales:returns.issueFinancial')}
          </Button>
        </>
      }
    >
      <p>{t('sales:returns.issueFinancialDescription')}</p>
      {changed && <p role="alert">{t('sales:returns.financialChanged')}</p>}
      <dl className="ui-details">
        <dt>{t('sales:invoices.subtotal')}</dt>
        <dd>{format.money(quoted.subtotalAmount, currency)}</dd>
        <dt>{t('sales:invoices.tax')}</dt>
        <dd>{format.money(quoted.taxAmount, currency)}</dd>
      </dl>
      <form id="financial-customer-credit-note" className="ui-form" onSubmit={submit}>
        <TextField
          label={t('sales:returns.number')}
          maxLength={24}
          value={creditNoteNo}
          disabled={locked}
          onChange={(event) => setNumber(event.target.value)}
        />
        <TextField
          label={t('sales:returns.reason')}
          maxLength={500}
          value={reason}
          disabled={locked}
          onChange={(event) => setReason(event.target.value)}
        />
      </form>
      {feedback}
    </Dialog>
  );
}

function ReverseCreditForm({
  note,
  locked,
  initial,
  onClose,
  onSubmit,
  error,
}: {
  note: CreditNote;
  locked: boolean;
  initial?: { creditNoteNo?: string; reason?: string };
  onClose: () => void;
  onSubmit: (body: { creditNoteNo: string; reason: string }) => void;
  error: ReactNode;
}) {
  const { t } = useTranslation();
  const [creditNoteNo, setNumber] = useState(initial?.creditNoteNo ?? '');
  const [reason, setReason] = useState(initial?.reason ?? '');
  return (
    <Dialog
      title={t('sales:returns.reverseTitle', { number: note.creditNoteNo })}
      onClose={() => !locked && onClose()}
      actions={
        <>
          <Button disabled={locked} onClick={onClose}>
            {t('shared:actions.cancel')}
          </Button>
          <Button
            type="submit"
            variant="danger"
            form="reverse-customer-credit-note"
            disabled={locked || !creditNoteNo.trim() || !reason.trim()}
          >
            {t('sales:returns.reverseCredit')}
          </Button>
        </>
      }
    >
      <p>{t('sales:returns.reverseDescription')}</p>
      <form
        id="reverse-customer-credit-note"
        className="ui-form"
        onSubmit={(event) => {
          event.preventDefault();
          if (!locked && creditNoteNo.trim() && reason.trim())
            onSubmit({ creditNoteNo: creditNoteNo.trim(), reason: reason.trim() });
        }}
      >
        <TextField
          label={t('sales:returns.reversalNumber')}
          maxLength={24}
          value={creditNoteNo}
          disabled={locked}
          onChange={(event) => setNumber(event.target.value)}
        />
        <TextField
          label={t('sales:returns.reason')}
          maxLength={500}
          value={reason}
          disabled={locked}
          onChange={(event) => setReason(event.target.value)}
        />
      </form>
      {error}
    </Dialog>
  );
}

function Returned({
  back,
  invoice,
  order,
}: {
  back: CreditNote['returns'][number];
  invoice: Invoice;
  order: Order | undefined;
}) {
  const { t } = useTranslation();
  const code = useLocations().data?.find((location) => location.locationId === back.locationId)?.locationCode;
  const line = invoice.lines.find((one) => one.orderLineId === back.orderLineId);
  const serialized = order?.lines.find((one) => one.orderLineId === back.orderLineId)?.progress?.isSerialized;
  return (
    <div>
      {line && <ItemQuantity itemId={line.itemId} value={back.quantity} />} {line && <ItemName id={line.itemId} />}
      {serialized && <SerialNumbers returnId={back.returnId} />}{' '}
      {t('sales:returns.into', { location: code ?? `#${back.locationId}` })}
    </div>
  );
}

function SerialNumbers({ returnId }: { returnId: number }) {
  const units = useReturnedUnits(returnId).data;
  return units ? <> ({units.map((unit) => unit.serialNumber).join(', ')})</> : null;
}
