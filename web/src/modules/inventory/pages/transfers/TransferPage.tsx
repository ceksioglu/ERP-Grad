import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { PageHeader, QueryView, SaveBar, Section, StatusBadge } from '@/shared/ui';
import { ReasonButton } from '../stock/ReasonButton';
import { stockKeys, useAllItems } from '../stock/queries';
import { useTransfer, useTransferUnits } from './queries';
import { transferTone, unitsOf, type Transfer } from './values';

/** One transfer: what moved, from where to where, its two movements and serial numbers, and taking it back while it can be. */
export function TransferPage() {
  const id = Number(useParams().id);
  const transfer = useTransfer(id);
  return (
    <QueryView query={transfer}>
      {(details) => <TransferDetails transfer={details} reloading={transfer.fetchStatus !== 'idle'} />}
    </QueryView>
  );
}

function TransferDetails({ transfer, reloading }: { transfer: Transfer; reloading: boolean }) {
  const { t } = useTranslation();
  const format = useFormat();
  const canWrite = useCan('Write.Inventory');
  const id = transfer.transferId;
  const items = useAllItems();
  const unit = unitsOf(items.data?.items).get(transfer.itemId);
  // Asked for unless the item is known to have none: the items list may not reach this one.
  const item = items.data?.items.find((one) => one.itemId === transfer.itemId);
  const hasSerials = !items.isPending && (item?.isSerialized ?? true);
  const units = useTransferUnits(id, hasSerials);
  const takeBack = useSave({ id: `inventory.transfer.${id}.take-back`, refresh: [stockKeys.all] });

  const actions = canWrite && !transfer.reversed && (
    <ReasonButton
      disabled={takeBack.locked || reloading}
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
      {hasSerials && (item !== undefined || units.isError || (units.data?.length ?? 0) > 0) && (
        <Section title={t('inventory:transfers.serials')}>
          <QueryView
            query={units}
            isEmpty={(moved) => moved.length === 0}
            empty={t('inventory:transfer.serialsNotRecorded')}
          >
            {(moved) => <div>{moved.map((one) => one.serialNumber).join(', ')}</div>}
          </QueryView>
        </Section>
      )}
    </div>
  );
}
