import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { Save } from '@/shared/api/saves';
import { Button, SaveBar, TextField } from '@/shared/ui';
import { orNull } from '../../optional-text';
import { taxNumberProblem } from '../../tax-numbers';
import type { Supplier, SupplierRequest, Values } from './values';

/**
 * A supplier's fields, for a new one and for changes. The API checks everything again; this catches the empty name,
 * payment terms that aren't whole days, and a VKN that can't be right, as the API would: only when it's new or
 * changed (an old number that stays as it was isn't checked again).
 */
export function SupplierForm({
  initial,
  saved,
  save,
  blocked = false,
  submitLabel,
  onSubmit,
}: {
  initial: Values;
  /** The supplier as saved, when changing one. */
  saved?: Supplier;
  save: Save<unknown>;
  /** Something else about it isn't settled, or it is being read again. Typing goes on; sending waits. */
  blocked?: boolean;
  submitLabel: string;
  onSubmit: (request: SupplierRequest) => void;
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
    const taxNumber = values.taxNumber.trim();
    if (taxNumber && taxNumber !== (saved?.taxNumber ?? '')) {
      const problem = taxNumberProblem(taxNumber, false);
      if (problem) found.taxNumber = t(`core:taxNumber.${problem}`);
    }
    const terms = values.paymentTermsDays.trim();
    if (terms !== '' && !/^\d+$/.test(terms)) found.paymentTermsDays = t('core:errors.days');
    setErrors(found);
    if (Object.keys(found).length > 0) return;

    onSubmit({
      supplierName: values.name.trim(),
      taxOffice: orNull(values.taxOffice),
      taxNumber: taxNumber || null,
      contactPerson: orNull(values.contactPerson),
      email: orNull(values.email),
      phone: orNull(values.phone),
      address: orNull(values.address),
      city: orNull(values.city),
      paymentTermsDays: terms === '' ? null : Number(terms),
    });
  }

  // Our own check first, then the API's message for the same field.
  const api = save.fieldErrors;
  return (
    <form className="ui-card ui-stack" onSubmit={submit} noValidate>
      <fieldset disabled={save.locked} className="ui-form">
        <TextField
          label={t('core:suppliers.fields.name')}
          value={values.name}
          onChange={change('name')}
          maxLength={150}
          error={errors.name ?? api.supplierName}
        />
        <TextField
          label={t('core:taxNumber.label')}
          hint={t('core:taxNumber.vknHint')}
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
          label={t('core:suppliers.fields.paymentTermsDays')}
          value={values.paymentTermsDays}
          onChange={change('paymentTermsDays')}
          inputMode="numeric"
          optional
          error={errors.paymentTermsDays ?? api.paymentTermsDays}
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
