import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { PageHeader, QueryView, SaveBar, StatusBadge } from '@/shared/ui';
import { ReasonButton } from './ReasonButton';
import { stockKeys, useMovement } from './queries';
import { directionTone, signedQuantity, type Movement } from './values';

/**
 * One stock movement: what moved where and when, who recorded it, and what reversed it or what it reverses. A stock
 * count's adjustment can be taken back here; other movements are corrected through their own document.
 */
export function MovementPage() {
  const id = Number(useParams().id);
  const movement = useMovement(id);
  return (
    <QueryView query={movement}>
      {(details) => <MovementDetails movement={details} reloading={movement.fetchStatus !== 'idle'} />}
    </QueryView>
  );
}

function MovementDetails({ movement, reloading }: { movement: Movement; reloading: boolean }) {
  const { t } = useTranslation();
  const format = useFormat();
  const canWrite = useCan('Write.Inventory');
  const id = movement.movementId;
  const takeBack = useSave({ id: `inventory.movement.${id}.take-back`, refresh: [stockKeys.all] });
  const fromCount = movement.movementType === 'ADJUSTMENT_IN' || movement.movementType === 'ADJUSTMENT_OUT';

  const actions = canWrite && fromCount && movement.reversedByMovementId == null && (
    <ReasonButton
      disabled={takeBack.locked || reloading}
      busy={takeBack.status === 'saving'}
      title={t('inventory:movement.takeBackTitle', { id })}
      message={t(`inventory:movement.takeBackMessage.${movement.movementType}`, {
        quantity: format.quantity(movement.quantity, movement.unitLabel),
      })}
      onConfirm={(reason) =>
        void takeBack.save(
          saveRequest('post', '/api/stock/adjustments/{id}/reverse', { params: { path: { id } }, body: { reason } }),
        )
      }
    >
      {t('inventory:takeBack.action')}
    </ReasonButton>
  );

  return (
    <div className="ui-stack">
      <PageHeader
        title={t('inventory:movement.title', { id })}
        description={<StatusBadge label={movement.movementTypeLabel} tone={directionTone(movement.direction)} />}
        back=".."
        actions={actions}
      />
      {takeBack.status !== 'idle' && <SaveBar save={takeBack} />}
      <dl className="ui-card ui-details">
        <dt>{t('inventory:fields.date')}</dt>
        <dd>{format.date(movement.movedOn)}</dd>
        <dt>{t('inventory:fields.location')}</dt>
        <dd>{movement.locationCode}</dd>
        <dt>{t('inventory:fields.item')}</dt>
        <dd>{`${movement.itemCode} – ${movement.itemName}`}</dd>
        <dt>{t('inventory:fields.quantity')}</dt>
        <dd>{signedQuantity(movement, format)}</dd>
        <dt>{t('inventory:fields.recordedBy')}</dt>
        <dd>
          {t('inventory:movement.recorded', {
            name: `${movement.recordedByName} (${movement.recordedByNo})`,
            at: format.dateTime(movement.recordedAt),
          })}
        </dd>
        {movement.reason && (
          <>
            <dt>{t('inventory:movement.reason')}</dt>
            <dd>{movement.reason}</dd>
          </>
        )}
        {movement.reversesMovementId != null && (
          <>
            <dt>{t('inventory:movement.reverses')}</dt>
            <dd>
              <Link to={`../${movement.reversesMovementId}`}>#{movement.reversesMovementId}</Link>
            </dd>
          </>
        )}
        {movement.reversedByMovementId != null && (
          <>
            <dt>{t('inventory:movement.reversedBy')}</dt>
            <dd>
              <Link to={`../${movement.reversedByMovementId}`}>#{movement.reversedByMovementId}</Link>
            </dd>
          </>
        )}
      </dl>
      <p>
        <Link to={`..?itemId=${movement.itemId}&locationId=${movement.locationId}`}>
          {t('inventory:movement.history', { item: movement.itemCode, location: movement.locationCode })}
        </Link>
      </p>
    </div>
  );
}
