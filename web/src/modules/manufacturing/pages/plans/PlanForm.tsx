import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { Save } from '@/shared/api/saves';
import { Button, DateField, SaveBar, TextField } from '@/shared/ui';
import type { PlanRequest, PlanValues } from './values';

/**
 * A plan's name and period, for a new plan and for a draft's changes. The API checks the period again (and that
 * every line stays inside it); this only catches what can't be sent.
 */
export function PlanForm({
  initial,
  save,
  blocked = false,
  reloading = false,
  submitLabel,
  onSubmit,
}: {
  initial: PlanValues;
  save: Save<unknown>;
  /** Another change to the same record isn't settled yet, such as its approval. */
  blocked?: boolean;
  /** The record is being read again. Typing goes on; sending waits. */
  reloading?: boolean;
  submitLabel: string;
  onSubmit: (request: PlanRequest) => void;
}) {
  const { t } = useTranslation();
  const [values, setValues] = useState(initial);
  const [errors, setErrors] = useState<Partial<Record<keyof PlanValues, string>>>({});

  const change = (field: keyof PlanValues) => (event: { target: { value: string } }) =>
    setValues((previous) => ({ ...previous, [field]: event.target.value }));

  function submit(event: FormEvent) {
    event.preventDefault();
    if (reloading) return; // Enter in a field
    const found: Partial<Record<keyof PlanValues, string>> = {};
    if (!values.name.trim()) found.name = t('shared:fields.required');
    if (!values.periodStart) found.periodStart = t('shared:fields.required');
    if (!values.periodEnd) found.periodEnd = t('shared:fields.required');
    setErrors(found);
    if (Object.keys(found).length > 0) return;
    onSubmit({ planName: values.name.trim(), periodStart: values.periodStart, periodEnd: values.periodEnd });
  }

  const api = save.fieldErrors;
  return (
    <form className="ui-card ui-stack" onSubmit={submit} noValidate>
      <fieldset disabled={save.locked || blocked} className="ui-form">
        <TextField
          label={t('manufacturing:plans.fields.name')}
          hint={t('manufacturing:plans.fields.nameHint')}
          value={values.name}
          onChange={change('name')}
          maxLength={150}
          error={errors.name ?? api.planName}
        />
        <DateField
          label={t('manufacturing:plans.fields.periodStart')}
          value={values.periodStart}
          onChange={change('periodStart')}
          error={errors.periodStart ?? api.periodStart}
        />
        <DateField
          label={t('manufacturing:plans.fields.periodEnd')}
          value={values.periodEnd}
          onChange={change('periodEnd')}
          error={errors.periodEnd ?? api.periodEnd}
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
