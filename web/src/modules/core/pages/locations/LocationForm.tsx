import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { Save } from '@/shared/api/saves';
import { Button, SaveBar, SelectField, TextField } from '@/shared/ui';
import { locationTypes, type LocationRequest, type Values } from './values';

/** A stock location's fields, for a new one and for changes. The API checks everything again. */
export function LocationForm({
  initial,
  save,
  blocked = false,
  submitLabel,
  onSubmit,
}: {
  initial: Values;
  save: Save<unknown>;
  /** Something else about it isn't settled, or it is being read again. Typing goes on; sending waits. */
  blocked?: boolean;
  submitLabel: string;
  onSubmit: (request: LocationRequest) => void;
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
    if (!values.code.trim()) found.code = t('shared:fields.required');
    if (!values.name.trim()) found.name = t('shared:fields.required');
    if (!values.type) found.type = t('shared:fields.required');
    setErrors(found);
    if (Object.keys(found).length > 0) return;

    onSubmit({ locationCode: values.code.trim(), locationName: values.name.trim(), locationType: values.type });
  }

  // Our own check first, then the API's message for the same field.
  const api = save.fieldErrors;
  return (
    <form className="ui-card ui-stack" onSubmit={submit} noValidate>
      <fieldset disabled={save.locked} className="ui-form">
        <TextField
          label={t('core:locations.fields.code')}
          hint={t('core:locations.fields.codeHint')}
          value={values.code}
          onChange={change('code')}
          maxLength={24}
          error={errors.code ?? api.locationCode}
        />
        <TextField
          label={t('core:locations.fields.name')}
          value={values.name}
          onChange={change('name')}
          maxLength={100}
          error={errors.name ?? api.locationName}
        />
        <SelectField
          label={t('core:locations.fields.type')}
          value={values.type}
          onChange={change('type')}
          options={locationTypes.map((type) => ({ value: type, label: t(`core:locations.types.${type}`) }))}
          placeholder={t('core:locations.fields.chooseType')}
          error={errors.type ?? api.locationType}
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
