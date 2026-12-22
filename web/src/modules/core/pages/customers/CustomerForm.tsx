import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { Save } from '@/shared/api/saves';
import { Button, SaveBar, SelectField, TextField } from '@/shared/ui';
import { orNull } from '../../optional-text';
import { taxNumberProblem } from '../../tax-numbers';
import { customerTypes, type Customer, type CustomerRequest, type Values } from './values';

/**
 * A customer's fields, for a new one and for changes. The API checks everything again; this catches the empty name
 * and type, and a tax number that can't be right for the type, as the API would: only when it's new or changed, or
 * the type changed (an old number that stays as it was isn't checked again).
 */
export function CustomerForm({
  initial,
  saved,
  save,
  blocked = false,
  submitLabel,
  onSubmit,
}: {
  initial: Values;
  /** The customer as saved, when changing one. */
  saved?: Customer;
  save: Save<unknown>;
  /** Something else about it isn't settled, or it is being read again. Typing goes on; sending waits. */
  blocked?: boolean;
  submitLabel: string;
  onSubmit: (request: CustomerRequest) => void;
}) {
  const { t } = useTranslation();
  const [values, setValues] = useState(initial);
  const [errors, setErrors] = useState<Partial<Record<keyof Values, string>>>({});

  const change = (field: keyof Values) => (event: { target: { value: string } }) =>
    setValues((previous) => ({ ...previous, [field]: event.target.value }));

  function submit(event: FormEvent) {
    event.preventDefault();
    if (blocked) return; // Enter in a field
    const found: Partial<Record<keyof Values, string>> = {};
    if (!values.name.trim()) found.name = t('shared:fields.required');
    if (!values.type) found.type = t('shared:fields.required');
    const taxNumber = values.taxNumber.trim();
    const changed = !saved || taxNumber !== (saved.taxNumber ?? '') || values.type !== saved.customerType;
    if (taxNumber && values.type && changed) {
      const problem = taxNumberProblem(taxNumber, values.type === 'INDIVIDUAL');
      if (problem) found.taxNumber = t(`core:taxNumber.${problem}`);
    }
    setErrors(found);
    if (Object.keys(found).length > 0) return;

    onSubmit({
      customerName: values.name.trim(),
      customerType: values.type,
      taxOffice: orNull(values.taxOffice),
      taxNumber: taxNumber || null,
      contactPerson: orNull(values.contactPerson),
      email: orNull(values.email),
      phone: orNull(values.phone),
      address: orNull(values.address),
      city: orNull(values.city),
    });
  }

  // Our own check first, then the API's message for the same field.
  const api = save.fieldErrors;
  const taxHint =
    values.type === 'INDIVIDUAL'
      ? t('core:taxNumber.tcknHint')
      : values.type === 'CORPORATE'
        ? t('core:taxNumber.vknHint')
        : t('core:taxNumber.eitherHint');
  return (
    <form className="ui-card ui-stack" onSubmit={submit} noValidate>
      <fieldset disabled={save.locked} className="ui-form">
        <TextField
          label={t('core:customers.fields.name')}
          value={values.name}
          onChange={change('name')}
          maxLength={150}
          error={errors.name ?? api.customerName}
        />
        <SelectField
          label={t('core:customers.fields.type')}
          value={values.type}
          onChange={change('type')}
          options={customerTypes.map((type) => ({ value: type, label: t(`core:customers.types.${type}`) }))}
          placeholder={t('core:customers.fields.chooseType')}
          error={errors.type ?? api.customerType}
        />
        <TextField
          label={t('core:taxNumber.label')}
          hint={taxHint}
          value={values.taxNumber}
          onChange={change('taxNumber')}
          inputMode="numeric"
          maxLength={20}
          optional
          error={errors.taxNumber ?? api.taxNumber}
        />
        <TextField
          label={t('core:contact.taxOffice')}
          value={values.taxOffice}
          onChange={change('taxOffice')}
          maxLength={60}
          optional
          error={api.taxOffice}
        />
        <TextField
          label={t('core:contact.contactPerson')}
          value={values.contactPerson}
          onChange={change('contactPerson')}
          maxLength={100}
          optional
          error={api.contactPerson}
        />
        <TextField
          label={t('core:contact.email')}
          value={values.email}
          onChange={change('email')}
          inputMode="email"
          autoComplete="off"
          maxLength={120}
          optional
          error={api.email}
        />
        <TextField
          label={t('core:contact.phone')}
          value={values.phone}
          onChange={change('phone')}
          inputMode="tel"
          maxLength={20}
          optional
          error={api.phone}
        />
        <TextField
          label={t('core:contact.city')}
          value={values.city}
          onChange={change('city')}
          maxLength={50}
          optional
          error={api.city}
        />
        <TextField
          label={t('core:contact.address')}
          value={values.address}
          onChange={change('address')}
          maxLength={250}
          optional
          error={api.address}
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
