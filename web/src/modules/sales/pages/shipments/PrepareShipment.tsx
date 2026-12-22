import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { Save } from '@/shared/api/saves';
import { parseDecimal, useFormat } from '@/shared/format';
import { NumberField, SelectField } from '@/shared/ui';
import { useItems } from '../orders/queries';
import { itemLabel, type Order } from '../orders/values';
import { EmployeeField } from './EmployeeField';
import { FormDialog } from './FormDialog';
import { useItemStock, useLocations } from './queries';
import { lineShipping, shippableLines, type PrepareRequest, type ShipmentDocument } from './values';

type Field = keyof PrepareRequest;

/** Which line ships, how much of it, from where, and who sees it off. Nothing leaves stock until they do. */
export function PrepareShipment({
  order,
  documents,
  employeeId,
  save,
  blocked,
  onSubmit,
  onClose,
}: {
  order: Order;
  documents: readonly ShipmentDocument[];
  /** The signed-in user, who is responsible unless they choose someone else. */
  employeeId: number;
  save: Save<unknown>;
  blocked: boolean;
  onSubmit: (request: PrepareRequest) => void;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const items = useItems().data?.items;
  const locations = useLocations().data ?? [];
  const pending = save.pending?.body as PrepareRequest | undefined;

  // A pending save's own line stays listed: if it was saved, that line may have nothing left to ship.
  const lines = order.lines.filter(
    (line) => shippableLines(order).includes(line) || line.orderLineId === pending?.orderLineId,
  );
  const suggested = (orderLineId: string) => {
    const line = lines.find((one) => String(one.orderLineId) === orderLineId);
    const toPrepare = line ? lineShipping(line, documents).toPrepare : 0;
    return toPrepare > 0 ? format.numberInput(toPrepare) : '';
  };
  const [values, setValues] = useState<Record<Field, string>>(() => {
    const orderLineId = String(pending?.orderLineId ?? (lines.length === 1 ? lines[0]!.orderLineId : ''));
    return {
      orderLineId,
      locationId: String(pending?.locationId ?? ''),
      responsibleEmployeeId: String(pending?.responsibleEmployeeId ?? employeeId),
      quantity: pending ? format.numberInput(pending.quantity) : suggested(orderLineId),
    };
  });
  const [errors, setErrors] = useState<Partial<Record<Field, string>>>({});

  const line = lines.find((one) => String(one.orderLineId) === values.orderLineId);
  const item = items?.find((one) => one.itemId === line?.itemId);
  const stock = useItemStock(line?.itemId);
  const shipping = line && lineShipping(line, documents);
  const nameOf = (itemId: number) => {
    const found = items?.find((one) => one.itemId === itemId);
    return found ? itemLabel(found) : `#${itemId}`;
  };

  const change = (field: Field) => (event: { target: { value: string } }) =>
    setValues((previous) => ({ ...previous, [field]: event.target.value }));

  function submit() {
    const found: typeof errors = {};
    for (const field of ['locationId', 'responsibleEmployeeId'] as const)
      if (!values[field]) found[field] = t('shared:fields.required');
    if (!line) found.orderLineId = t('shared:fields.required'); // or it was chosen, and has shipped since
    const quantity = parseDecimal(values.quantity);
    if (quantity === null) found.quantity = t('shared:fields.required');
    else if (Number.isNaN(quantity)) found.quantity = t('shared:fields.number');
    setErrors(found);
    if (Object.keys(found).length > 0) return;
    onSubmit({
      orderLineId: Number(values.orderLineId),
      locationId: Number(values.locationId),
      responsibleEmployeeId: Number(values.responsibleEmployeeId),
      quantity: quantity!,
    });
  }

  const api = save.fieldErrors;
  return (
    <FormDialog
      title={t('sales:shipments.prepareTitle')}
      save={save}
      submitLabel={t('sales:shipments.prepare')}
      blocked={blocked}
      onSubmit={submit}
      onClose={onClose}
    >
      <SelectField
        label={t('sales:shipments.line')}
        value={line ? values.orderLineId : ''}
        onChange={(event) => {
          const orderLineId = event.target.value;
          setValues((previous) => ({ ...previous, orderLineId, quantity: suggested(orderLineId) }));
        }}
        placeholder={t('sales:shipments.chooseLine')}
        options={lines.map((one) => ({
          value: String(one.orderLineId),
          label: t('sales:shipments.lineOption', { no: one.lineNo, item: nameOf(one.itemId) }),
        }))}
        error={errors.orderLineId ?? api.orderLineId}
      />
      <NumberField
        label={t('sales:shipments.quantity')}
        hint={
          shipping &&
          [
            t('sales:shipments.left', { quantity: format.quantity(shipping.left, item?.unitLabel) }),
            shipping.prepared > 0 &&
              t('sales:shipments.alreadyPrepared', { quantity: format.quantity(shipping.prepared, item?.unitLabel) }),
          ]
            .filter(Boolean)
            .join(' ')
        }
        value={values.quantity}
        onChange={change('quantity')}
        error={errors.quantity ?? api.quantity}
      />
      <SelectField
        label={t('sales:shipments.from')}
        value={values.locationId}
        onChange={change('locationId')}
        placeholder={t('sales:shipments.chooseLocation')}
        options={locations
          .filter((location) => location.isActive || String(location.locationId) === values.locationId)
          .map((location) => {
            const name = `${location.locationCode} – ${location.locationName}`;
            return {
              value: String(location.locationId),
              label:
                line && stock.data
                  ? t('sales:shipments.withStock', {
                      location: name,
                      quantity: format.quantity(stock.data.get(location.locationId) ?? 0, item?.unitLabel),
                    })
                  : name,
            };
          })}
        error={errors.locationId ?? api.locationId}
      />
      <EmployeeField
        value={values.responsibleEmployeeId}
        onChange={change('responsibleEmployeeId')}
        error={errors.responsibleEmployeeId ?? api.responsibleEmployeeId}
      />
    </FormDialog>
  );
}
