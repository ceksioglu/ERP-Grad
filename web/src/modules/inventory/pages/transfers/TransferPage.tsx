import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { PageHeader, QueryView, SaveBar, StatusBadge } from '@/shared/ui';
import { ReasonButton } from '../stock/ReasonButton';
import { stockKeys, useAllItems } from '../stock/queries';
import { useTransfer } from './queries';
import { transferTone, unitsOf, type Transfer } from './values';

/** One transfer: what moved, from where to where, its two movements, and taking it back while it can be. */
export function TransferPage() {
  const id = Number(useParams().id);
  const transfer = useTransfer(id);
  return <QueryView query={transfer}>{(details) => <TransferDetails transfer={details} />}</QueryView>;
}

function TransferDetails({ transfer }: { transfer: Transfer }) {
  const { t } = useTranslation();
  const format = useFormat();
  const canWrite = useCan('Write.Inventory');
  const id = transfer.transferId;
  const unit = unitsOf(useAllItems().data?.items).get(transfer.itemId);
  const takeBack = useSave({ id: `inventory.transfer.${id}.take-back`, refresh: [stockKeys.all] });

  const actions = canWrite && !transfer.reversed && (
    <ReasonButton
      disabled={takeBack.locked}
      busy={takeBack.status === 'saving'}
      title={t('inventory:transfer.takeBackTitle', { id })}
      message={t('inventory:transfer.takeBackMessage', {
        quantity: format.quantity(transfer.quantity, unit),
        from: transfer.fromLocationCode,
        to: transfer.toLocationCode,
      })}
      onConfirm={(reason) =>
        void takeBack.save(
          saveRequest('post', '/api/stock/transfers/{id}/reverse', { params: { path: { id } }, body: { reason } }),
        )
      }
    >
      {t('inventory:takeBack.action')}
    </ReasonButton>
  );

  return (
    <div className="ui-stack">
      <PageHeader
        title={t('inventory:transfer.title', { id })}
        description={
          <StatusBadge
            label={t(`inventory:transfers.reversed.${transfer.reversed}`)}
            tone={transferTone(transfer.reversed)}
          />
        }
        back=".."
        actions={actions}
      />
      {takeBack.status !== 'idle' && <SaveBar save={takeBack} />}
      <dl className="ui-card ui-details">
        <dt>{t('inventory:fields.date')}</dt>
        <dd>{format.date(transfer.movedOn)}</dd>
        <dt>{t('inventory:fields.item')}</dt>
        <dd>{`${transfer.itemCode} – ${transfer.itemName}`}</dd>
        <dt>{t('inventory:fields.quantity')}</dt>
        <dd>{format.quantity(transfer.quantity, unit)}</dd>
        <dt>{t('inventory:transfers.from')}</dt>
        <dd>{transfer.fromLocationCode}</dd>
        <dt>{t('inventory:transfers.to')}</dt>
        <dd>{transfer.toLocationCode}</dd>
        <dt>{t('inventory:transfer.movements')}</dt>
        <dd>
          <Link to={`/inventory/movements/${transfer.outMovementId}`}>
            {t('inventory:transfer.out', { id: transfer.outMovementId })}
          </Link>
          {', '}
          <Link to={`/inventory/movements/${transfer.inMovementId}`}>
            {t('inventory:transfer.in', { id: transfer.inMovementId })}
          </Link>
        </dd>
      </dl>
      {transfer.reversed && <p>{t('inventory:transfer.reversedNote')}</p>}
    </div>
  );
}
