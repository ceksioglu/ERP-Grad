import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { DataTable, PageHeader, QueryView, SaveBar, Section, type Column } from '@/shared/ui';
import { Action } from '../../common/Action';
import { purchasingKeys, settled, useNames, usePayment, type Payment } from '../../common/queries';

type Allocation = Payment['allocations'][number];

/** One payment or refund: which invoices it settled, and reversing it. */
export function PaymentPage() {
  const id = Number(useParams().id);
  const payment = usePayment(id);
  return (
    <QueryView query={payment}>
      {(details) => <PaymentDetails details={details} blocked={!settled(payment)} />}
    </QueryView>
  );
}

function PaymentDetails({ details, blocked }: { details: Payment; blocked: boolean }) {
  const { t } = useTranslation();
  const format = useFormat();
  const names = useNames();
  const canWrite = useCan('Write.Purchasing');
  const id = details.paymentId;
  const reverse = useSave({ id: `purchasing.payment.${id}.reverse`, refresh: [purchasingKeys.all] });
  const money = (value: number) => format.money(value, details.currencyCode);

  const columns: Column<Allocation>[] = [
    {
      key: 'invoice',
      header: t('purchasing:invoices.fields.no'),
      cell: (row) => <Link to={`/purchasing/invoices/${row.invoiceId}`}>{row.invoiceNo}</Link>,
    },
    { key: 'amount', header: t('purchasing:payments.fields.amount'), align: 'end', cell: (row) => money(row.amount) },
  ];

  return (
    <div className="ui-stack">
      <PageHeader
        title={t('purchasing:payments.one', { no: details.paymentNo })}
        description={details.paymentTypeLabel}
        back=".."
        actions={
          canWrite &&
          details.reversesPaymentId === null &&
          details.reversedByPaymentId === null && (
            <Action
              save={reverse}
              blocked={blocked}
              variant="danger"
              title={t('purchasing:payments.reverseTitle', { no: details.paymentNo })}
              message={t('purchasing:payments.reverseMessage')}
              request={() => saveRequest('post', '/api/supplier-payments/{id}/reverse', { params: { path: { id } } })}
            >
              {t('purchasing:payments.reverse')}
            </Action>
          )
        }
      />
      {reverse.status !== 'idle' && <SaveBar save={reverse} />}
      <dl className="ui-card ui-details">
        <dt>{t('purchasing:fields.supplier')}</dt>
        <dd>{names.supplier(details.supplierId)}</dd>
        <dt>{t('purchasing:payments.fields.paidOn')}</dt>
        <dd>{format.date(details.paidOn)}</dd>
        <dt>{t('purchasing:payments.fields.method')}</dt>
        <dd>{details.paymentMethodLabel ?? details.paymentMethod}</dd>
        <dt>{t('purchasing:payments.fields.amount')}</dt>
        <dd>{money(details.amount)}</dd>
        {details.bankReference && (
          <>
            <dt>{t('purchasing:payments.fields.bankReference')}</dt>
            <dd>{details.bankReference}</dd>
          </>
        )}
        {details.reversesPaymentId !== null && (
          <>
            <dt>{t('purchasing:payments.reverses')}</dt>
            <dd>
              <Link to={`../${details.reversesPaymentId}`}>#{details.reversesPaymentId}</Link>
            </dd>
          </>
        )}
        {details.reversedByPaymentId !== null && (
          <>
            <dt>{t('purchasing:payments.reversedBy')}</dt>
            <dd>
              <Link to={`../${details.reversedByPaymentId}`}>#{details.reversedByPaymentId}</Link>
            </dd>
          </>
        )}
      </dl>
      <Section title={t('purchasing:payments.allocationsTitle')}>
        <DataTable
          caption={t('purchasing:payments.allocationsTitle')}
          columns={columns}
          rows={details.allocations}
          rowKey={(row) => row.allocationId}
        />
      </Section>
    </div>
  );
}
