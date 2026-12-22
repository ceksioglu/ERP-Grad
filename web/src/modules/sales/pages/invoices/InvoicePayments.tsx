import { useEffect } from 'react';
import { useTranslation } from 'react-i18next';
import { saveRequest } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { Button, DataTable, QueryView, SaveBar, Section, StatusBadge, type Column } from '@/shared/ui';
import type { Order } from '../orders/values';
import { usePaymentSaves } from './payment-saves';
import { PaymentForm } from './PaymentForm';
import { usePayments } from './queries';
import { apiToday, canPay, canTakeBack, takenBack, type Invoice, type Payment } from './values';

/**
 * The money received for an invoice, recorded after it came in. One recorded by mistake is taken back with an entry of
 * its own, so both stay in the history.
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
  const blocked = saves.locked || reloading || payments.fetchStatus !== 'idle';

  return (
    <Section
      title={t('sales:payments.title')}
      description={canWrite && canPay(invoice) && t('sales:payments.description')}
      actions={
        canWrite &&
        canPay(invoice) && (
          <Button
            variant="primary"
            disabled={blocked || !payments.isSuccess}
            onClick={() => saves.open({ kind: 'record' })}
          >
            {t('sales:payments.record')}
          </Button>
        )
      }
    >
      <QueryView query={payments}>
        {(rows) => (
          <Payments invoice={invoice} today={apiToday(order) ?? ''} payments={rows} saves={saves} blocked={blocked} />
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
}: {
  invoice: Invoice;
  today: string;
  payments: Payment[];
  saves: ReturnType<typeof usePaymentSaves>;
  blocked: boolean;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const canWrite = useCan('Write.Sales');
  const path = { orderId: invoice.orderId, invoiceId: invoice.invoiceId };
  const reversed = takenBack(payments);
  const numberOf = (id: number) => payments.find((one) => one.paymentId === id)?.paymentNo ?? `#${id}`;

  const { dialog, dismiss } = saves;
  // An open dialog closes when it stops applying: someone else paid the rest, or took this payment back. While its
  // save waits for an answer it stays, for Retry.
  const about =
    dialog?.kind === 'takeBack'
      ? payments.find((one) => one.paymentId === dialog.paymentId && (saves.locked || canTakeBack(one, payments)))
      : undefined;
  const recording = dialog?.kind === 'record' && (saves.locked || canPay(invoice));
  const over = dialog !== null && !about && !recording;
  useEffect(() => {
    if (over) dismiss();
  }, [over, dismiss]);

  const columns: Column<Payment>[] = [
    { key: 'number', header: t('sales:payments.number'), nowrap: true, cell: (row) => row.paymentNo },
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
          t('sales:payments.takesBack', { number: numberOf(row.reversesPaymentId) })
        ),
    },
    { key: 'paidOn', header: t('sales:payments.paidOn'), nowrap: true, cell: (row) => format.date(row.paidOn) },
    {
      key: 'amount',
      header: t('sales:payments.amount'),
      align: 'end',
      cell: (row) => format.money(row.amount, row.currencyCode),
    },
    ...(canWrite && payments.some((row) => canTakeBack(row, payments))
      ? [
          {
            key: 'actions',
            header: <span className="visually-hidden">{t('sales:payments.actions')}</span>,
            align: 'end' as const,
            cell: (row: Payment) =>
              canTakeBack(row, payments) && (
                <Button
                  variant="ghost"
                  disabled={blocked}
                  onClick={() => saves.open({ kind: 'takeBack', paymentId: row.paymentId })}
                >
                  {t('sales:payments.takeBack')}
                </Button>
              ),
          },
        ]
      : []),
  ];

  const common = { today, currency: invoice.currencyCode, blocked, onClose: saves.close };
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
      {saves.takeBack.status !== 'idle' && !about && <SaveBar save={saves.takeBack} />}
      {recording && (
        <PaymentForm
          {...common}
          title={t('sales:payments.recordTitle', { number: invoice.invoiceNo })}
          message={t('sales:payments.recordMessage')}
          submitLabel={t('sales:payments.record')}
          earliest={invoice.issuedOn}
          balance={invoice.balanceDue}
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
      {about && (
        <PaymentForm
          {...common}
          title={t('sales:payments.takeBackTitle', { number: about.paymentNo })}
          message={t('sales:payments.takeBackMessage', { amount: format.money(about.amount, about.currencyCode) })}
          submitLabel={t('sales:payments.takeBack')}
          earliest={about.paidOn}
          save={saves.takeBack}
          onSubmit={({ paymentNo, paidOn }) =>
            void saves.takeBack.save(
              saveRequest('post', '/api/sales-orders/{orderId}/invoices/{invoiceId}/payments/{paymentId}/reverse', {
                params: { path: { ...path, paymentId: about.paymentId } },
                body: { paymentNo, paidOn },
              }),
            )
          }
        />
      )}
    </>
  );
}
