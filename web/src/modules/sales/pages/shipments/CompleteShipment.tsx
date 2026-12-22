import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { Save } from '@/shared/api/saves';
import { parseDecimal, useFormat } from '@/shared/format';
import { NumberField } from '@/shared/ui';
import { useItem } from '../orders/queries';
import { itemLabel, type OrderLine } from '../orders/values';
import { FormDialog } from './FormDialog';
import { useItemStock, useUnitsAt } from './queries';
import { SerialNumbersField } from './SerialNumbersField';
import type { CompleteRequest, ShipmentDocument } from './values';

/**
 * What actually left, dated today by the API's clock (it takes no other day). This is what moves the stock. For a
 * serial-numbered item, the units that leave are ticked instead of typing how many (SAL-16).
 */
export function CompleteShipment({
  document,
  line,
  from,
  save,
  blocked,
  onSubmit,
  onClose,
}: {
  document: ShipmentDocument;
  line: OrderLine;
  /** The location's code. */
  from: string;
  save: Save<unknown>;
  blocked: boolean;
  onSubmit: (request: CompleteRequest) => void;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const item = useItem(line.itemId);
  const stock = useItemStock(line.itemId);
  const pending = save.pending?.body as CompleteRequest | undefined;
  const shippedOn = pending?.shippedOn ?? line.progress?.shipmentDate;
  // Another shipment of this line may have left since this one was prepared, so less may be left on the order.
  const left = line.progress?.remainingToShipQuantity ?? document.preparedQuantity;
  const most = Math.min(document.preparedQuantity, left);
  const [quantity, setQuantity] = useState(format.numberInput(pending?.quantity ?? most));
  const [serials, setSerials] = useState(pending?.serialNumbers ?? []);
  const [error, setError] = useState<string>();
  const serialized = line.progress?.isSerialized ?? false;
  const units = useUnitsAt(serialized ? line.itemId : undefined, document.locationId);
  // The units on offer are being read again, or couldn't be: shipping waits until they are the ones here now.
  const unitsReloading = serialized && (units.fetchStatus !== 'idle' || !units.isSuccess);

  /** Why this many can't leave, if they can't. */
  const tooMany = (count: number) =>
    count > document.preparedQuantity
      ? t('sales:shipments.overPrepared')
      : count > left
        ? t('sales:shipments.overLeft', { quantity: format.quantity(left, item?.unitLabel) })
        : undefined;

  function submitSerials() {
    const here = new Set(units.data?.map((unit) => unit.serialNumber));
    const gone = serials.filter((serial) => !here.has(serial));
    const found =
      serials.length === 0
        ? t('sales:shipments.serialsRequired')
        : gone.length > 0
          ? t('sales:shipments.serialsGone', { serials: gone.join(', ') })
          : tooMany(serials.length);
    setError(found);
    if (!found && shippedOn) onSubmit({ quantity: serials.length, shippedOn, serialNumbers: serials });
  }

  function submit() {
    const value = parseDecimal(quantity);
    const found =
      value === null ? t('shared:fields.required') : Number.isNaN(value) ? t('shared:fields.number') : tooMany(value);
    setError(found);
    if (!found && shippedOn) onSubmit({ quantity: value!, shippedOn });
  }

  return (
    <FormDialog
      title={t('sales:shipments.completeTitle', { number: document.shipmentNumber })}
      save={save}
      submitLabel={t('sales:shipments.complete')}
      blocked={blocked || unitsReloading}
      onSubmit={serialized ? submitSerials : submit}
      onClose={onClose}
    >
      <p>
        {t('sales:shipments.completeMessage', {
          item: item ? itemLabel(item) : `#${line.itemId}`,
          location: from,
          date: format.date(shippedOn),
        })}
      </p>
      {serialized ? (
        <SerialNumbersField
          units={units}
          chosen={serials}
          onChange={(next) => {
            setSerials(next);
            setError(undefined); // it was about the choice before this one
          }}
          prepared={document.preparedQuantity}
          onHand={stock.data?.get(document.locationId)}
          unitLabel={item?.unitLabel}
          locked={save.locked}
          error={error ?? save.fieldErrors.serialNumbers ?? save.fieldErrors.quantity ?? save.fieldErrors.shippedOn}
        />
      ) : (
        <NumberField
          label={t('sales:shipments.quantity')}
          hint={[
            t('sales:shipments.completeHint', {
              quantity: format.quantity(document.preparedQuantity, item?.unitLabel),
            }),
            stock.data &&
              t('sales:shipments.onHand', {
                location: from,
                quantity: format.quantity(stock.data.get(document.locationId) ?? 0, item?.unitLabel),
              }),
          ]
            .filter(Boolean)
            .join(' ')}
          value={quantity}
          onChange={(event) => setQuantity(event.target.value)}
          error={error ?? save.fieldErrors.quantity ?? save.fieldErrors.shippedOn}
        />
      )}
    </FormDialog>
  );
}
