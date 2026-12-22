import { useId, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { Save } from '@/shared/api/saves';
import { parseDecimal, useFormat } from '@/shared/format';
import { Button, DateField, Dialog, NumberField, SaveBar, SelectField, type SelectOption } from '@/shared/ui';
import { useManufacturableItems, useOrderLinesToPlan } from './queries';
import type { LineValues, PlanLine, PlanLineRequest } from './values';

/**
 * A plan line in a dialog: the item, the customer order line it's for (or stock), how much, and when. Choosing an
 * order line fills in what's left to plan. The API checks the rest (MFG-1, MFG-5 to MFG-8) and its refusal shows here.
 */
export function PlanLineForm({
  title,
  initial,
  current,
  save,
  blocked,
  submitLabel,
  onSubmit,
  onClose,
}: {
  title: string;
  initial: LineValues;
  /** The saved line, so its item and order line are listed even when the pickers no longer offer them. */
  current?: PlanLine;
  save: Save<unknown>;
  /** Something else about the plan isn't settled, or it is being read again. Typing goes on; sending waits. */
  blocked: boolean;
  submitLabel: string;
  onSubmit: (request: PlanLineRequest) => void;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const formId = useId();
  const [values, setValues] = useState(initial);
  const [errors, setErrors] = useState<Partial<Record<keyof LineValues, string>>>({});
  const items = useManufacturableItems();
  const itemId = values.itemId ? Number(values.itemId) : null;
  const orderLines = useOrderLinesToPlan(itemId);

  const itemOptions: SelectOption[] = (items.data?.items ?? []).map((item) => ({
    value: String(item.itemId),
    label: `${item.itemCode} – ${item.itemName}`,
  }));
  if (current && !itemOptions.some((option) => option.value === String(current.itemId))) {
    itemOptions.unshift({ value: String(current.itemId), label: `${current.itemCode} – ${current.itemName}` });
  }
  const unit =
    items.data?.items.find((item) => item.itemId === itemId)?.unitLabel ??
    (current?.itemId === itemId ? current?.unitLabel : undefined);

  const available = orderLines.data?.items ?? [];
  const orderOptions: SelectOption[] = available.map((line) => ({
    value: String(line.salesOrderLineId),
    label: t('manufacturing:plans.lines.orderOption', {
      order: line.salesOrderNo,
      line: line.lineNo,
      left: format.quantity(line.leftToPlan, line.unitLabel),
    }),
  }));
  if (
    current?.salesOrderLineId &&
    current.itemId === itemId &&
    !orderOptions.some((option) => option.value === String(current.salesOrderLineId))
  ) {
    orderOptions.unshift({ value: String(current.salesOrderLineId), label: current.salesOrderNo ?? '' });
  }
  const chosen = available.find((line) => String(line.salesOrderLineId) === values.orderLineId);

  const change = (field: keyof LineValues) => (event: { target: { value: string } }) =>
    setValues((previous) => ({ ...previous, [field]: event.target.value }));

  function chooseItem(value: string) {
    setValues((previous) => ({ ...previous, itemId: value, orderLineId: '' }));
  }

  function chooseOrderLine(value: string) {
    const line = available.find((candidate) => String(candidate.salesOrderLineId) === value);
    setValues((previous) => ({
      ...previous,
      orderLineId: value,
      quantity: line && previous.quantity === '' ? format.numberInput(line.leftToPlan) : previous.quantity,
    }));
  }

  function submit(event: FormEvent) {
    event.preventDefault();
    if (blocked) return; // Enter in a field
    const quantity = parseDecimal(values.quantity);
    const found: Partial<Record<keyof LineValues, string>> = {};
    if (!values.itemId) found.itemId = t('shared:fields.required');
    if (quantity === null) found.quantity = t('shared:fields.required');
    else if (Number.isNaN(quantity)) found.quantity = t('shared:fields.number');
    if (!values.start) found.start = t('shared:fields.required');
    if (!values.finish) found.finish = t('shared:fields.required');
    setErrors(found);
    if (Object.keys(found).length > 0) return;
    onSubmit({
      itemId: Number(values.itemId),
      salesOrderLineId: values.orderLineId ? Number(values.orderLineId) : null,
      plannedQuantity: quantity!,
      plannedStartDate: values.start,
      plannedFinishDate: values.finish,
    });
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
            label={t('manufacturing:plans.lines.item')}
            value={values.itemId}
            onChange={(event) => chooseItem(event.target.value)}
            options={itemOptions}
            placeholder={t('manufacturing:plans.lines.chooseItem')}
            error={errors.itemId ?? api.itemId}
          />
          <SelectField
            label={t('manufacturing:plans.lines.for')}
            value={values.orderLineId}
            onChange={(event) => chooseOrderLine(event.target.value)}
            options={orderOptions}
            placeholder={t('manufacturing:plans.lines.forStock')}
            disabled={!itemId}
            hint={
              chosen
                ? t('manufacturing:plans.lines.orderHint', {
                    ordered: format.quantity(chosen.quantity, chosen.unitLabel),
                    left: format.quantity(chosen.leftToPlan, chosen.unitLabel),
                    date: format.date(chosen.orderedOn),
                  })
                : t('manufacturing:plans.lines.forHint')
            }
            error={api.salesOrderLineId}
          />
          <NumberField
            label={t('manufacturing:plans.lines.quantity')}
            hint={unit && t('manufacturing:plans.lines.quantityHint', { unit })}
            value={values.quantity}
            onChange={change('quantity')}
            error={errors.quantity ?? api.plannedQuantity}
          />
          <DateField
            label={t('manufacturing:plans.lines.start')}
            value={values.start}
            onChange={change('start')}
            error={errors.start ?? api.plannedStartDate}
          />
          <DateField
            label={t('manufacturing:plans.lines.finish')}
            value={values.finish}
            onChange={change('finish')}
            error={errors.finish ?? api.plannedFinishDate}
          />
        </fieldset>
        <SaveBar save={save} />
      </form>
    </Dialog>
  );
}
