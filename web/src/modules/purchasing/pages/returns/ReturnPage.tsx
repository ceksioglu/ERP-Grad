import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { useFormat } from '@/shared/format';
import { PageHeader, QueryView } from '@/shared/ui';
import { useNames, useOrder, useReturn, type Return } from '../../common/queries';

/** One return to a supplier: what went back, from where, and whether a credit note covers it yet. */
export function ReturnPage() {
  const id = Number(useParams().id);
  const found = useReturn(id);
  return <QueryView query={found}>{(details) => <ReturnDetails details={details} />}</QueryView>;
}

function ReturnDetails({ details }: { details: Return }) {
  const { t } = useTranslation();
  const format = useFormat();
  const names = useNames();
  const order = useOrder(details.orderId);
  return (
    <div className="ui-stack">
      <PageHeader title={t('purchasing:returns.one', { id: details.returnId })} back=".." />
      <dl className="ui-card ui-details">
        <dt>{t('purchasing:fields.order')}</dt>
        <dd>
          <Link to={`/purchasing/orders/${details.orderId}`}>{order.data?.orderNo ?? `#${details.orderId}`}</Link>
        </dd>
        <dt>{t('purchasing:lines.quantity')}</dt>
        <dd>{format.quantity(details.quantity)}</dd>
        <dt>{t('purchasing:receipts.fields.location')}</dt>
        <dd>{names.location(details.locationId)}</dd>
        <dt>{t('purchasing:returns.fields.reason')}</dt>
        <dd>{details.reason}</dd>
        <dt>{t('purchasing:receipts.fields.movement')}</dt>
        <dd>{details.movementId}</dd>
        <dt>{t('purchasing:returns.fields.creditNote')}</dt>
        <dd>{details.creditNoteId ? t('purchasing:returns.credited') : t('purchasing:returns.notCredited')}</dd>
      </dl>
    </div>
  );
}
