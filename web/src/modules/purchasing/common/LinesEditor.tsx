import { useTranslation } from 'react-i18next';
import { Button, NumberField, SelectField } from '@/shared/ui';
import { emptyLine, type LineErrors, type LineValues } from './lines';
import { useItems } from './queries';

/**
 * The lines of a new requisition or order: an item that can be bought, a quantity and an optional price. The API
 * checks everything again and its messages show under the form.
 */
export function LinesEditor({
  lines,
  errors,
  priceLabel,
  onChange,
}: {
  lines: readonly LineValues[];
  errors: readonly LineErrors[];
  priceLabel: string;
  onChange: (lines: LineValues[]) => void;
}) {
  const { t } = useTranslation();
  const items = useItems();
  const options = (items.data?.items ?? [])
    .filter((item) => item.isPurchasable && item.isActive)
    .map((item) => ({ value: String(item.itemId), label: `${item.itemCode} – ${item.itemName}` }));

  const change = (index: number, field: keyof LineValues) => (event: { target: { value: string } }) =>
    onChange(lines.map((line, at) => (at === index ? { ...line, [field]: event.target.value } : line)));

  return (
    <div className="ui-stack">
      {lines.map((line, index) => (
        <fieldset key={index} className="ui-row" aria-label={t('purchasing:lines.line', { number: index + 1 })}>
          <SelectField
            label={t('purchasing:lines.item')}
            value={line.itemId}
            onChange={change(index, 'itemId')}
            options={options}
            placeholder={t('purchasing:lines.chooseItem')}
            error={errors[index]?.itemId}
          />
          <NumberField
            label={t('purchasing:lines.quantity')}
            value={line.quantity}
            onChange={change(index, 'quantity')}
            error={errors[index]?.quantity}
          />
          <NumberField
            label={priceLabel}
            value={line.price}
            onChange={change(index, 'price')}
            optional
            error={errors[index]?.price}
          />
          {lines.length > 1 && (
            <Button type="button" variant="ghost" onClick={() => onChange(lines.filter((_, at) => at !== index))}>
              {t('purchasing:lines.remove')}
            </Button>
          )}
        </fieldset>
      ))}
      <div>
        <Button type="button" onClick={() => onChange([...lines, emptyLine])}>
          {t('purchasing:lines.add')}
        </Button>
      </div>
    </div>
  );
}
