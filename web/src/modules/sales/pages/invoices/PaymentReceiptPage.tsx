import { useQuery } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { api, read } from '@/shared/api/client';
import { useFormat } from '@/shared/format';
import { PageHeader, QueryView } from '@/shared/ui';
import { invoiceKeys } from './queries';

function routeId(value: string | undefined): number {
  if (!value || !/^\d+$/.test(value)) return 0;
  const id = Number(value);
  return id > 0 && id <= 2_147_483_647 ? id : 0;
}

/** The payment number and amount come from a fresh read of the exact order/invoice/payment, not from browser storage. */
export function PaymentReceiptPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const params = useParams();
  const orderId = routeId(params.id);
  const invoiceId = routeId(params.invoiceId);
  const paymentId = routeId(params.paymentId);
  const valid = orderId > 0 && invoiceId > 0 && paymentId > 0;
  const receipt = useQuery({
    queryKey: [...invoiceKeys.one(orderId, invoiceId), 'receipt', paymentId],
    enabled: valid,
    gcTime: 0,
    queryFn: async ({ signal }) => {
      const data = await read(
        (signal) =>
          api.GET('/api/sales-orders/{orderId}/invoices/{invoiceId}/payments/{paymentId}', {
            params: { path: { orderId, invoiceId, paymentId } },
            signal,
          }),
        signal,
      );
      if (data.invoiceId !== invoiceId || data.paymentId !== paymentId) throw new Error('Unexpected receipt');
      return data;
    },
  });

  return (
    <div className="ui-stack">
      <PageHeader title={t('sales:payments.receiptTitle')} back=".." />
      {valid ? (
        <QueryView query={receipt}>
          {(row) => (
            <dl className="ui-card ui-details">
              <dt>{t('sales:payments.receiptOrder')}</dt>
              <dd>{orderId}</dd>
              <dt>{t('sales:payments.receiptInvoice')}</dt>
              <dd>{row.invoiceId}</dd>
              <dt>{t('sales:payments.receiptId')}</dt>
              <dd>{row.paymentId}</dd>
              <dt>{t('sales:payments.number')}</dt>
              <dd>{row.paymentNo}</dd>
              <dt>{t('sales:payments.paidOn')}</dt>
              <dd>{format.date(row.paidOn)}</dd>
              <dt>{t('sales:payments.amount')}</dt>
              <dd>{format.money(row.amount, row.currencyCode)}</dd>
              {row.reversesPaymentId != null && (
                <>
                  <dt>{t('sales:payments.receiptReverses')}</dt>
                  <dd>
                    <Link to={`../payments/${row.reversesPaymentId}`}>#{row.reversesPaymentId}</Link>
                  </dd>
                </>
              )}
            </dl>
          )}
        </QueryView>
      ) : (
        <p role="alert">{t('sales:payments.receiptInvalid')}</p>
      )}
    </div>
  );
}
