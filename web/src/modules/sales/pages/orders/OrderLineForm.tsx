import { useId, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { Save } from '@/shared/api/saves';
import { parseDecimal, useFormat } from '@/shared/format';
import { Button, Dialog, NumberField, SaveBar, SelectField } from '@/shared/ui';
import { useItems } from './queries';
import { itemLabel, listPriceCurrency, type LineValues, type OrderLineRequest } from './values';

/**
 * An order line in a dialog: the item, how many, the price of one and its tax rate. Choosing an item fills in its list
 * price. The API checks the rest (SAL-4, SAL-5, CORE-6) and its refusal shows here.
 */
export function OrderLineForm({
  title,
  initial,
  currencyCode,
  save,
  blocked,
  submitLabel,
  onSubmit,
  onClose,
}: {
  title: string;
  initial: LineValues;
  currencyCode: string;
  save: Save<unknown>;
  /** The order is being confirmed or read again. Typing goes on; sending waits. */
  blocked: boolean;
  submitLabel: string;
  onSubmit: (request: OrderLineRequest) => void;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const formId = useId();
  const [values, setValues] = useState(initial);
  const [errors, setErrors] = useState<Partial<Record<keyof LineValues, string>>>({});
  const items = useItems().data?.items ?? [];
  const chosen = items.find((item) => String(item.itemId) === values.itemId);

  const change = (field: keyof LineValues) => (event: { target: { value: string } }) =>
    setValues((previous) => ({ ...previous, [field]: event.target.value }));

  function chooseItem(value: string) {
    const item = items.find((candidate) => String(candidate.itemId) === value);
    // List prices are in lira, so an order in another currency gets no price filled in.
    const price = currencyCode === listPriceCurrency ? item?.listPrice : null;
    setValues((previous) => ({ ...previous, itemId: value, unitPrice: format.numberInput(price) }));
  }

  function submit(event: FormEvent) {
    event.preventDefault();
    if (blocked) return; // Enter in a field
    const found: typeof errors = {};
    const number = (field: 'quantity' | 'unitPrice' | 'taxRate') => {
      const value = parseDecimal(values[field]);
      if (value === null) found[field] = t('shared:fields.required');
      else if (Number.isNaN(value)) found[field] = t('shared:fields.number');
      return value ?? 0;
    };
    if (!values.itemId) found.itemId = t('shared:fields.required');
    const body: OrderLineRequest = {
      itemId: Number(values.itemId),
      quantity: number('quantity'),
      unitPrice: number('unitPrice'),
      taxRate: number('taxRate'),
    };
    setErrors(found);
    if (Object.keys(found).length === 0) onSubmit(body);
  }

  const api = save.fieldErrors;
  return (
    <Dialog
      title={title}
      onClose={() => !save.locked && onClose()}
      actions={
        <>
          <Button onClick={onClose} disabled={save.locked}>
            {t('shared:actions.cancel')}
          </Button>
          <Button type="submit" form={formId} variant="primary" disabled={save.locked || blocked}>
            {submitLabel}
          </Button>
        </>
      }
    >
      <form id={formId} className="ui-stack" onSubmit={submit} noValidate>
        <fieldset disabled={save.locked} className="ui-form">
          <SelectField
            label={t('sales:orders.lines.item')}
            value={values.itemId}
            onChange={(event) => chooseItem(event.target.value)}
            placeholder={t('sales:orders.lines.chooseItem')}
            // The line's own item stays listed, even if it's no longer for sale.
            options={items
              .filter((item) => (item.isActive && item.isSellable) || item === chosen)
              .map((item) => ({ value: String(item.itemId), label: itemLabel(item) }))}
            error={errors.itemId ?? api.itemId}
          />
          <NumberField
            label={t('sales:orders.lines.quantity')}
            hint={chosen && t('sales:orders.lines.quantityHint', { unit: chosen.unitLabel })}
            value={values.quantity}
            onChange={change('quantity')}
            error={errors.quantity ?? api.quantity}
          />
          <NumberField
            label={t('sales:orders.lines.unitPrice')}
            hint={t('sales:orders.lines.priceHint', { currency: currencyCode })}
            value={values.unitPrice}
            onChange={change('unitPrice')}
            error={errors.unitPrice ?? api.unitPrice}
          />
          <NumberField
            label={t('sales:orders.lines.taxRate')}
            hint={t('sales:orders.lines.taxHint')}
            value={values.taxRate}
            onChange={change('taxRate')}
            error={errors.taxRate ?? api.taxRate}
          />
        </fieldset>
        <SaveBar save={save} />
      </form>
    </Dialog>
  );
}
