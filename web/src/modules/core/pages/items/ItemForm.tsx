import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { Save } from '@/shared/api/saves';
import { parseDecimal } from '@/shared/format';
import {
  Button,
  CheckboxField,
  FieldGroup,
  NumberField,
  SaveBar,
  SelectField,
  TextField,
  type SelectOption,
} from '@/shared/ui';
import { useCategories, useUnits } from './queries';
import { itemRoles, tooManyDecimals, type ItemRequest, type Values } from './values';

type Errors = Partial<Record<keyof Values | 'roles', string>>;

/**
 * An item's fields, for a new one and for changes. The API checks everything again; this catches what can't be sent
 * and the item's rules (CORE-1: at least one use, and a sellable item has a list price; CORE-11: a serial-numbered
 * item isn't bought), so their messages show next to their fields, and shows the API's messages next to theirs.
 */
export function ItemForm({
  initial,
  save,
  blocked = false,
  submitLabel,
  editing = false,
  onSubmit,
}: {
  initial: Values;
  save: Save<unknown>;
  /** Something else about the item isn't settled, or it is being read again. Typing goes on; sending waits. */
  blocked?: boolean;
  submitLabel: string;
  /** Changing a saved item: its unit (CORE-5) and serial numbers (CORE-11) can't change once it's used, so they say so. */
  editing?: boolean;
  onSubmit: (request: ItemRequest) => void;
}) {
  const { t } = useTranslation();
  const categories = useCategories();
  const units = useUnits();
  const [values, setValues] = useState(initial);
  const [errors, setErrors] = useState<Errors>({});

  const categoryOptions: SelectOption[] = (categories.data ?? []).map((category) => ({
    value: category.categoryCode,
    label: category.categoryLabel,
  }));
  const unitOptions: SelectOption[] = (units.data ?? []).map((unit) => ({
    value: unit.unitCode,
    label: unit.unitLabel,
  }));

  const change = (field: keyof Values) => (event: { target: { value: string } }) =>
    setValues((previous) => ({ ...previous, [field]: event.target.value }));
  const tick = (field: keyof Values) => (event: { target: { checked: boolean } }) =>
    setValues((previous) => ({ ...previous, [field]: event.target.checked }));

  /** A number field: null when empty, else the number, with its own message when it isn't one the API keeps. */
  function amount(field: keyof Values, places: number, found: Errors): number | null {
    const value = parseDecimal(values[field] as string);
    if (value === null) return null;
    if (Number.isNaN(value)) found[field] = t('shared:fields.number');
    else if (value < 0) found[field] = t('core:items.errors.negative');
    else if (tooManyDecimals(value, places)) found[field] = t('core:items.errors.decimals', { count: places });
    return value;
  }

  function submit(event: FormEvent) {
    event.preventDefault();
    if (blocked) return; // Enter in a field
    const found: Errors = {};
    if (!values.code.trim()) found.code = t('shared:fields.required');
    if (!values.name.trim()) found.name = t('shared:fields.required');
    if (!values.categoryCode) found.categoryCode = t('shared:fields.required');
    if (!values.unitCode) found.unitCode = t('shared:fields.required');
    if (!itemRoles.some((role) => values[role])) found.roles = t('core:items.errors.noRole');
    if (values.isSerialized && values.isPurchasable) found.isSerialized = t('core:items.errors.serializedBought');
    const standardCost = amount('standardCost', 2, found);
    const listPrice = amount('listPrice', 2, found);
    const reorderLevel = amount('reorderLevel', 3, found);
    if (values.isSellable && listPrice === null) found.listPrice = t('core:items.errors.priceWhenSellable');
    const leadTime = values.leadTimeDays.trim();
    if (leadTime !== '' && !/^\d+$/.test(leadTime)) found.leadTimeDays = t('core:items.errors.days');
    setErrors(found);
    if (Object.keys(found).length > 0) return;

    onSubmit({
      itemCode: values.code.trim(),
      itemName: values.name.trim(),
      description: values.description.trim() || null,
      categoryCode: values.categoryCode,
      unitCode: values.unitCode,
      isPurchasable: values.isPurchasable,
      isManufacturable: values.isManufacturable,
      isConsumable: values.isConsumable,
      isSellable: values.isSellable,
      isSerialized: values.isSerialized,
      standardCost,
      listPrice,
      reorderLevel,
      leadTimeDays: leadTime === '' ? null : Number(leadTime),
    });
  }

  // Our own check first, then the API's message for the same field.
  const api = save.fieldErrors;
  return (
    <form className="ui-card ui-stack" onSubmit={submit} noValidate>
      <fieldset disabled={save.locked} className="ui-form">
        <TextField
          label={t('core:items.fields.code')}
          hint={t('core:items.fields.codeHint')}
          value={values.code}
          onChange={change('code')}
          maxLength={20}
          error={errors.code ?? api.itemCode}
        />
        <TextField
          label={t('core:items.fields.name')}
          value={values.name}
          onChange={change('name')}
          maxLength={150}
          error={errors.name ?? api.itemName}
        />
        <TextField
          label={t('core:items.fields.description')}
          value={values.description}
          onChange={change('description')}
          optional
          error={api.description}
        />
        <SelectField
          label={t('core:items.fields.category')}
          value={values.categoryCode}
          onChange={change('categoryCode')}
          options={categoryOptions}
          placeholder={t('core:items.fields.chooseCategory')}
          error={errors.categoryCode ?? api.categoryCode}
        />
        <SelectField
          label={t('core:items.fields.unit')}
          hint={editing ? t('core:items.fields.unitHint') : undefined}
          value={values.unitCode}
          onChange={change('unitCode')}
          options={unitOptions}
          placeholder={t('core:items.fields.chooseUnit')}
          error={errors.unitCode ?? api.unitCode}
        />
        <FieldGroup label={t('core:items.fields.roles')} hint={t('core:items.fields.rolesHint')} error={errors.roles}>
          {itemRoles.map((role) => (
            <CheckboxField
              key={role}
              label={t(`core:items.roles.${role}`)}
              checked={values[role]}
              onChange={tick(role)}
            />
          ))}
        </FieldGroup>
        <FieldGroup
          label={t('core:items.fields.tracking')}
          hint={editing ? t('core:items.fields.serializedHint') : undefined}
          error={errors.isSerialized}
        >
          <CheckboxField
            label={t('core:items.fields.isSerialized')}
            checked={values.isSerialized}
            onChange={tick('isSerialized')}
          />
        </FieldGroup>
        <NumberField
          label={t('core:items.fields.listPrice')}
          hint={t('core:items.fields.listPriceHint')}
          value={values.listPrice}
          onChange={change('listPrice')}
          optional={!values.isSellable}
          error={errors.listPrice ?? api.listPrice}
        />
        <NumberField
          label={t('core:items.fields.standardCost')}
          value={values.standardCost}
          onChange={change('standardCost')}
          optional
          error={errors.standardCost ?? api.standardCost}
        />
        <NumberField
          label={t('core:items.fields.reorderLevel')}
          hint={t('core:items.fields.reorderLevelHint')}
          value={values.reorderLevel}
          onChange={change('reorderLevel')}
          optional
          error={errors.reorderLevel ?? api.reorderLevel}
        />
        <TextField
          label={t('core:items.fields.leadTimeDays')}
          value={values.leadTimeDays}
          onChange={change('leadTimeDays')}
          inputMode="numeric"
          optional
          error={errors.leadTimeDays ?? api.leadTimeDays}
        />
      </fieldset>
      <SaveBar save={save}>
        <Button type="submit" variant="primary" disabled={save.locked || blocked}>
          {submitLabel}
        </Button>
      </SaveBar>
    </form>
  );
}
