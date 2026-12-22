import { useId, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { Save } from '@/shared/api/saves';
import { parseDecimal, useFormat } from '@/shared/format';
import { Button, Dialog, NumberField, SaveBar, SelectField, type SelectOption } from '@/shared/ui';
import { useActiveItems } from './queries';
import { perUnit, useBomNumbers, type Bom, type BomLine, type BomLineRequest, type LineValues } from './values';

/**
 * A BOM line in a dialog: the component, how much of it goes into the BOM's base quantity, and how much more is lost
 * in production. The components offered are the active, consumable items that aren't on the BOM yet, nor the item
 * itself. The API checks the rest (MFG-1, MFG-2 cycles, duplicates) and its refusal shows here.
 */
export function BomLineForm({
  title,
  initial,
  bom,
  current,
  save,
  blocked,
  submitLabel,
  onSubmit,
  onClose,
}: {
  title: string;
  initial: LineValues;
  bom: Bom;
  /** The saved line, so its component is listed even when the picker no longer offers it. */
  current?: BomLine;
  save: Save<unknown>;
  /** Something else about the BOM isn't settled, or it is being read again. Typing goes on; sending waits. */
  blocked: boolean;
  submitLabel: string;
  onSubmit: (request: BomLineRequest) => void;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const numbers = useBomNumbers();
  const formId = useId();
  const [values, setValues] = useState(initial);
  const [errors, setErrors] = useState<Partial<Record<keyof LineValues, string>>>({});
  const items = useActiveItems();

  const taken = new Set(
    bom.lines.filter((line) => line.bomLineId !== current?.bomLineId).map((line) => line.componentItemId),
  );
  const offered = (items.data?.items ?? []).filter(
    (item) => item.isConsumable && item.itemId !== bom.itemId && !taken.has(item.itemId),
  );
  const options: SelectOption[] = offered.map((item) => ({
    value: String(item.itemId),
    label: `${item.itemCode} – ${item.itemName}`,
  }));
  if (current && !options.some((option) => option.value === String(current.componentItemId))) {
    options.unshift({
      value: String(current.componentItemId),
      label: `${current.componentCode} – ${current.componentName}`,
    });
  }
  const componentId = Number(values.componentId);
  const unit =
    offered.find((item) => item.itemId === componentId)?.unitLabel ??
    (current?.componentItemId === componentId ? current.unitLabel : undefined);

  const change = (field: keyof LineValues) => (event: { target: { value: string } }) =>
    setValues((previous) => ({ ...previous, [field]: event.target.value }));

  // What one unit of the item would take, as typed: a preview, marked as one (docs/frontend-guide.md, section 6).
  const typedQuantity = parseDecimal(values.quantityPer);
  const typedScrap = parseDecimal(values.scrapPercent) ?? 0;
  const preview =
    unit && typedQuantity !== null && typedQuantity > 0 && !Number.isNaN(typedScrap)
      ? t('manufacturing:boms.lines.perUnitPreview', {
          quantity: numbers.quantity(
            perUnit({ quantityPer: typedQuantity, scrapPercent: typedScrap }, bom.baseQuantity),
            unit,
          ),
        })
      : undefined;

  function submit(event: FormEvent) {
    event.preventDefault();
    if (blocked) return; // Enter in a field
    const quantityPer = parseDecimal(values.quantityPer);
    const scrapPercent = parseDecimal(values.scrapPercent);
    const found: Partial<Record<keyof LineValues, string>> = {};
    if (!values.componentId) found.componentId = t('shared:fields.required');
    if (quantityPer === null) found.quantityPer = t('shared:fields.required');
    else if (Number.isNaN(quantityPer)) found.quantityPer = t('shared:fields.number');
    if (scrapPercent !== null && Number.isNaN(scrapPercent)) found.scrapPercent = t('shared:fields.number');
    setErrors(found);
    if (Object.keys(found).length > 0) return;
    onSubmit({ componentItemId: componentId, quantityPer: quantityPer!, scrapPercent: scrapPercent ?? 0 });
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
            label={t('manufacturing:boms.lines.component')}
            hint={t('manufacturing:boms.lines.componentHint')}
            value={values.componentId}
            onChange={change('componentId')}
            options={options}
            placeholder={t('manufacturing:boms.lines.chooseComponent')}
            error={errors.componentId ?? api.componentItemId}
          />
          <NumberField
            label={t('manufacturing:boms.lines.quantity')}
            hint={unit && t('manufacturing:boms.lines.quantityHint', { unit, base: format.quantity(bom.baseQuantity) })}
            value={values.quantityPer}
            onChange={change('quantityPer')}
            error={errors.quantityPer ?? api.quantityPer}
          />
          <NumberField
            label={t('manufacturing:boms.lines.scrap')}
            hint={
              preview
                ? `${t('manufacturing:boms.lines.scrapHint')} ${preview}`
                : t('manufacturing:boms.lines.scrapHint')
            }
            optional
            value={values.scrapPercent}
            onChange={change('scrapPercent')}
            error={errors.scrapPercent ?? api.scrapPercent}
          />
        </fieldset>
        <SaveBar save={save} />
      </form>
    </Dialog>
  );
}
