import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { Save } from '@/shared/api/saves';
import { parseDecimal, useFormat } from '@/shared/format';
import { NumberField } from '@/shared/ui';
import { useItem } from '../orders/queries';
import { itemLabel, type OrderLine } from '../orders/values';
import { FormDialog } from './FormDialog';
import { useItemStock } from './queries';
import type { CompleteRequest, ShipmentDocument } from './values';

/** What actually left, dated today by the API's clock (it takes no other day). This is what moves the stock. */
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
  const [quantity, setQuantity] = useState(format.numberInput(pending?.quantity ?? document.preparedQuantity));
  const [error, setError] = useState<string>();

  function submit() {
    const value = parseDecimal(quantity);
    const found =
      value === null
        ? t('shared:fields.required')
        : Number.isNaN(value)
          ? t('shared:fields.number')
          : value > document.preparedQuantity
            ? t('sales:shipments.overPrepared')
            : undefined;
    setError(found);
    if (!found && shippedOn) onSubmit({ quantity: value!, shippedOn });
  }

  return (
    <FormDialog
      title={t('sales:shipments.completeTitle', { number: document.shipmentNumber })}
      save={save}
      submitLabel={t('sales:shipments.complete')}
      blocked={blocked}
      onSubmit={submit}
      onClose={onClose}
    >
      <p>
        {t('sales:shipments.completeMessage', {
          item: item ? itemLabel(item) : `#${line.itemId}`,
          location: from,
          date: format.date(shippedOn),
        })}
      </p>
      <NumberField
        label={t('sales:shipments.quantity')}
        hint={[
          t('sales:shipments.completeHint', { quantity: format.quantity(document.preparedQuantity, item?.unitLabel) }),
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
    </FormDialog>
  );
}
