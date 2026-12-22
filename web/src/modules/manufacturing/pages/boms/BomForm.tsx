import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { Save } from '@/shared/api/saves';
import { parseDecimal } from '@/shared/format';
import { Button, DateField, NumberField, SaveBar, SelectField } from '@/shared/ui';
import { useManufacturableItems } from '../plans/queries';
import type { BomValues, NewBomRequest } from './values';

/**
 * A BOM's base quantity and the days it's in effect: for a new BOM, with the item it makes; for a draft's changes,
 * without (the item stays). The API checks the dates and the item again (MFG-1); this only catches what can't be sent.
 */
export function BomForm({
  initial,
  withItem,
  save,
  blocked = false,
  reloading = false,
  submitLabel,
  onSubmit,
}: {
  initial: BomValues;
  /** A new BOM: choose the item, and an empty first day means today. */
  withItem?: boolean;
  save: Save<unknown>;
  /** Another change to the same record isn't settled yet, such as its approval. */
  blocked?: boolean;
  /** The record is being read again. Typing goes on; sending waits. */
  reloading?: boolean;
  submitLabel: string;
  onSubmit: (request: NewBomRequest) => void;
}) {
  const { t } = useTranslation();
  const [values, setValues] = useState(initial);
  const [errors, setErrors] = useState<Partial<Record<keyof BomValues, string>>>({});
  const items = useManufacturableItems();
  const unit = items.data?.items.find((item) => String(item.itemId) === values.itemId)?.unitLabel;

  const change = (field: keyof BomValues) => (event: { target: { value: string } }) =>
    setValues((previous) => ({ ...previous, [field]: event.target.value }));

  function submit(event: FormEvent) {
    event.preventDefault();
    if (reloading) return; // Enter in a field
    const baseQuantity = parseDecimal(values.baseQuantity);
    const found: Partial<Record<keyof BomValues, string>> = {};
    if (withItem && !values.itemId) found.itemId = t('shared:fields.required');
    if (baseQuantity === null) found.baseQuantity = t('shared:fields.required');
    else if (Number.isNaN(baseQuantity)) found.baseQuantity = t('shared:fields.number');
    if (!withItem && !values.effectiveFrom) found.effectiveFrom = t('shared:fields.required');
    setErrors(found);
    if (Object.keys(found).length > 0) return;
    onSubmit({
      itemId: withItem ? Number(values.itemId) : null,
      baseQuantity: baseQuantity!,
      effectiveFrom: values.effectiveFrom || null,
      effectiveTo: values.effectiveTo || null,
    });
  }

  const api = save.fieldErrors;
  return (
    <form className="ui-card ui-stack" onSubmit={submit} noValidate>
      <fieldset disabled={save.locked || blocked} className="ui-form">
        {withItem && (
          <SelectField
            label={t('manufacturing:boms.fields.item')}
            hint={t('manufacturing:boms.fields.itemHint')}
            value={values.itemId}
            onChange={change('itemId')}
            options={(items.data?.items ?? []).map((item) => ({
              value: String(item.itemId),
              label: `${item.itemCode} – ${item.itemName}`,
            }))}
            placeholder={t('manufacturing:boms.fields.chooseItem')}
            error={errors.itemId ?? api.itemId}
          />
        )}
        <NumberField
          label={t('manufacturing:boms.fields.baseQuantity')}
          hint={
            unit
              ? t('manufacturing:boms.fields.baseQuantityUnitHint', { unit })
              : t('manufacturing:boms.fields.baseQuantityHint')
          }
          value={values.baseQuantity}
          onChange={change('baseQuantity')}
          error={errors.baseQuantity ?? api.baseQuantity}
        />
        <DateField
          label={t('manufacturing:boms.fields.effectiveFrom')}
          hint={withItem ? t('manufacturing:boms.fields.effectiveFromHint') : undefined}
          optional={withItem}
          value={values.effectiveFrom}
          onChange={change('effectiveFrom')}
          error={errors.effectiveFrom ?? api.effectiveFrom}
        />
        <DateField
          label={t('manufacturing:boms.fields.effectiveTo')}
          hint={t('manufacturing:boms.fields.effectiveToHint')}
          optional
          value={values.effectiveTo}
          onChange={change('effectiveTo')}
          error={api.effectiveTo}
        />
      </fieldset>
      <SaveBar save={save}>
        <Button type="submit" variant="primary" disabled={save.locked || blocked || reloading}>
          {submitLabel}
        </Button>
      </SaveBar>
    </form>
  );
}
