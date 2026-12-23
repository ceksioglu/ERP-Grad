import { Link } from 'react-router';
import { useEffect } from 'react';
import { useTranslation } from 'react-i18next';
import { saveRequest } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { Button, DataTable, Message, QueryView, SaveBar, Section, StatusBadge, type Column } from '@/shared/ui';
import type { Order } from '../orders/values';
import { useCreditNotes } from '../returns/queries';
import { canRefund } from '../returns/values';
import { usePaymentSaves } from './payment-saves';
import { PaymentForm } from './PaymentForm';
import { usePayments } from './queries';
import { apiToday, canPay, canTakeBack, takenBack, type Invoice, type Payment } from './values';

/**
 * The money received for an invoice, recorded after it came in, and what was given back after a credit. A payment
 * recorded by mistake is taken back with an entry of its own, so both stay in the history.
 */
export function InvoicePayments({
  invoice,
  order,
  reloading,
}: {
  invoice: Invoice;
  order: Order | undefined;
  /** The invoice is being read again. Its balance limits what can be paid, so nothing is sent meanwhile. */
  reloading: boolean;
}) {
  const { t } = useTranslation();
  const canWrite = useCan('Write.Sales');
  const payments = usePayments(invoice.orderId, invoice.invoiceId);
  const saves = usePaymentSaves(invoice.orderId, invoice.invoiceId);
  const recoverBlocked = reloading || payments.fetchStatus !== 'idle';
  const blocked = saves.locked || recoverBlocked;
  const refund = canRefund(invoice);

  return (
    <Section
      title={t('sales:payments.title')}
      description={canWrite && (refund ? t('sales:payments.owed') : canPay(invoice) && t('sales:payments.description'))}
      actions={
        canWrite &&
        (refund || canPay(invoice)) && (
          <Button
            variant="primary"
            disabled={blocked || !payments.isSuccess}
            onClick={() => saves.open({ kind: refund ? 'refund' : 'record' })}
          >
            {t(refund ? 'sales:payments.refund' : 'sales:payments.record')}
          </Button>
        )
      }
    >
      {saves.notice && <Message tone="warning">{t(`sales:payments.privacy.${saves.notice}`)}</Message>}
      <QueryView query={payments}>
        {(rows) => (
          <Payments
            invoice={invoice}
            today={apiToday(order) ?? ''}
            payments={rows}
            saves={saves}
            blocked={blocked}
            recoverBlocked={recoverBlocked}
          />
        )}
      </QueryView>
    </Section>
  );
}

function Payments({
  invoice,
  today,
  payments,
  saves,
  blocked,
  recoverBlocked,
}: {
  invoice: Invoice;
  today: string;
  payments: Payment[];
  saves: ReturnType<typeof usePaymentSaves>;
  blocked: boolean;
  recoverBlocked: boolean;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const canWrite = useCan('Write.Sales');
  const notes = useCreditNotes(invoice.orderId, invoice.invoiceId);
  const path = { orderId: invoice.orderId, invoiceId: invoice.invoiceId };
  const reversed = takenBack(payments);
  const canReverse = (one: Payment) => invoice.status === 'ISSUED' && canTakeBack(one, payments);
  const numberOf = (id: number) => payments.find((one) => one.paymentId === id)?.paymentNo ?? `#${id}`;

  const { dialog, dismiss } = saves;
  // An open dialog closes when it stops applying: someone else paid the rest, or took this payment back. While its
  // save waits for an answer it stays, for Retry.
  const about =
    dialog?.kind === 'takeBack' || dialog?.kind === 'takeBackRefund'
      ? payments.find(
          (one) =>
            one.paymentId === dialog.paymentId &&
            one.paymentType === (dialog.kind === 'takeBackRefund' ? 'REFUND' : 'PAYMENT') &&
            (saves.locked || canReverse(one)),
        )
      : undefined;
  const reversingRefund = dialog?.kind === 'takeBackRefund';
  const reversalSave = reversingRefund ? saves.takeBackRefund : saves.takeBack;
  const recording = dialog?.kind === 'record' && (saves.locked || canPay(invoice));
  const refunding = dialog?.kind === 'refund' && (saves.locked || canRefund(invoice));
  // A refund can't be dated before what it comes from: the last payment and the last credit.
  const refundFrom = [
    invoice.issuedOn,
    ...payments.map((one) => one.paidOn),
    ...(notes.data ?? []).map((n) => n.issuedOn),
  ]
    .sort()
    .at(-1)!;
  const over = dialog !== null && !about && !recording && !refunding;
  useEffect(() => {
    if (over) dismiss();
  }, [over, dismiss]);

  const columns: Column<Payment>[] = [
    {
      key: 'number',
      header: t('sales:payments.number'),
      nowrap: true,
      cell: (row) =>
        row.paymentType === 'PAYMENT' ? <Link to={`payments/${row.paymentId}`}>{row.paymentNo}</Link> : row.paymentNo,
    },
    {
      key: 'type',
      header: t('sales:payments.type'),
      cell: (row) =>
        row.reversesPaymentId == null ? (
          <>
            {row.paymentTypeLabel}
            {reversed.has(row.paymentId) && (
              <>
                {' '}
                <StatusBadge label={t('sales:payments.takenBack')} tone="neutral" />
              </>
            )}
          </>
        ) : (
          t(row.paymentType === 'REFUND' ? 'sales:payments.reversesRefund' : 'sales:payments.takesBack', {
            number: numberOf(row.reversesPaymentId),
          })
        ),
    },
    { key: 'paidOn', header: t('sales:payments.paidOn'), nowrap: true, cell: (row) => format.date(row.paidOn) },
    {
      key: 'amount',
      header: t('sales:payments.amount'),
      align: 'end',
      cell: (row) => format.money(row.amount, row.currencyCode),
    },
    ...(canWrite && payments.some(canReverse)
      ? [
          {
            key: 'actions',
            header: <span className="visually-hidden">{t('sales:payments.actions')}</span>,
            align: 'end' as const,
            cell: (row: Payment) =>
              canReverse(row) && (
                <Button
                  variant="ghost"
                  disabled={blocked}
                  onClick={() =>
                    saves.open({
                      kind: row.paymentType === 'REFUND' ? 'takeBackRefund' : 'takeBack',
                      paymentId: row.paymentId,
                    })
                  }
                >
                  {t(row.paymentType === 'REFUND' ? 'sales:payments.reverseRefund' : 'sales:payments.takeBack')}
                </Button>
              ),
          },
        ]
      : []),
  ];

  const money = (value: number) => format.money(value, invoice.currencyCode);
  const common = { today, blocked, recoverBlocked, recoveryNotice: saves.notice, onClose: saves.close };
  return (
    <>
      {payments.length === 0 ? (
        <p className="ui-state">{t('sales:payments.empty')}</p>
      ) : (
        <DataTable
          caption={t('sales:payments.title')}
          columns={columns}
          rows={payments}
          rowKey={(row) => row.paymentId}
        />
      )}
      {saves.record.status !== 'idle' && !recording && <SaveBar save={saves.record} />}
      {saves.takeBack.status !== 'idle' && (!about || reversingRefund) && <SaveBar save={saves.takeBack} />}
      {saves.takeBackRefund.status !== 'idle' && (!about || !reversingRefund) && (
        <SaveBar save={saves.takeBackRefund} />
      )}
      {saves.refund.status !== 'idle' && !refunding && <SaveBar save={saves.refund} />}
      {recording && (
        <PaymentForm
          {...common}
          title={t('sales:payments.recordTitle', { number: invoice.invoiceNo })}
          message={t('sales:payments.recordMessage')}
          submitLabel={t('sales:payments.record')}
          earliest={invoice.issuedOn}
          most={invoice.balanceDue}
          amountHint={t('sales:payments.amountHint', { balance: money(invoice.balanceDue) })}
          overMost={t('sales:payments.overBalance')}
          save={saves.record}
          onSubmit={({ amount, ...body }) =>
            void saves.record.save(
              saveRequest('post', '/api/sales-orders/{orderId}/invoices/{invoiceId}/payments', {
                params: { path },
                body: { ...body, amount: amount! },
              }),
            )
          }
        />
      )}
      {refunding && (
        <PaymentForm
          {...common}
          title={t('sales:payments.refundTitle', { number: invoice.invoiceNo })}
          message={t('sales:payments.refundMessage')}
          submitLabel={t('sales:payments.refund')}
          earliest={refundFrom}
          blocked={blocked || notes.fetchStatus !== 'idle'}
          recoverBlocked={recoverBlocked || notes.fetchStatus !== 'idle'}
          most={-invoice.balanceDue}
          amountHint={t('sales:payments.refundHint', { amount: money(-invoice.balanceDue) })}
          overMost={t('sales:payments.overOwed')}
          save={saves.refund}
          onSubmit={({ amount, ...body }) =>
            void saves.refund.save(
              saveRequest('post', '/api/sales-orders/{orderId}/invoices/{invoiceId}/refunds', {
                params: { path },
                body: { ...body, amount: amount! },
              }),
            )
          }
        />
      )}
      {about && (
        <PaymentForm
          {...common}
          title={t(reversingRefund ? 'sales:payments.reverseRefundTitle' : 'sales:payments.takeBackTitle', {
            number: about.paymentNo,
          })}
          message={t(reversingRefund ? 'sales:payments.reverseRefundMessage' : 'sales:payments.takeBackMessage', {
            amount: format.money(about.amount, about.currencyCode),
          })}
          submitLabel={t(reversingRefund ? 'sales:payments.reverseRefund' : 'sales:payments.takeBack')}
          earliest={about.paidOn}
          save={reversalSave}
          onSubmit={({ paymentNo, paidOn }) => {
            const body = { paymentNo, paidOn };
            const request = reversingRefund
              ? saveRequest('post', '/api/sales-orders/{orderId}/invoices/{invoiceId}/refunds/{refundId}/reverse', {
                  params: { path: { ...path, refundId: about.paymentId } },
                  body,
                })
              : saveRequest('post', '/api/sales-orders/{orderId}/invoices/{invoiceId}/payments/{paymentId}/reverse', {
                  params: { path: { ...path, paymentId: about.paymentId } },
                  body,
                });
            void reversalSave.save(request);
          }}
        />
      )}
    </>
  );
}
