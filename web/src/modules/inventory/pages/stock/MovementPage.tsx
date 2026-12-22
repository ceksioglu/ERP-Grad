import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { useFormat } from '@/shared/format';
import { PageHeader, QueryView, StatusBadge } from '@/shared/ui';
import { useMovement } from './queries';
import { directionTone, signedQuantity, type Movement } from './values';

/** One stock movement: what moved where and when, who recorded it, and what reversed it or what it reverses. */
export function MovementPage() {
  const id = Number(useParams().id);
  const movement = useMovement(id);
  return <QueryView query={movement}>{(details) => <MovementDetails movement={details} />}</QueryView>;
}

function MovementDetails({ movement }: { movement: Movement }) {
  const { t } = useTranslation();
  const format = useFormat();
  return (
    <div className="ui-stack">
      <PageHeader
        title={t('inventory:movement.title', { id: movement.movementId })}
        description={<StatusBadge label={movement.movementTypeLabel} tone={directionTone(movement.direction)} />}
        back=".."
      />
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
