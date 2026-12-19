import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { Save } from '@/shared/api/saves';
import { parseDecimal } from '@/shared/format';
import { Button, NumberField, SaveBar, SelectField, TextField, type SelectOption } from '@/shared/ui';
import { useDepartments } from './queries';
import type { Values, WorkCenterRequest } from './values';

/**
 * A work centre's fields, for a new one and for changes. The API checks everything again; this only catches what
 * can't be sent (an empty field, a number that isn't one), and shows the API's messages next to their fields.
 */
export function WorkCenterForm({
  initial,
  save,
  submitLabel,
  current,
  onSubmit,
}: {
  initial: Values;
  save: Save<unknown>;
  submitLabel: string;
  /** The saved department, listed even when it has been retired since. */
  current?: SelectOption;
  onSubmit: (request: WorkCenterRequest) => void;
}) {
  const { t } = useTranslation();
  const departments = useDepartments();
  const [values, setValues] = useState(initial);
  const [errors, setErrors] = useState<Partial<Record<keyof Values, string>>>({});

  const options: SelectOption[] = (departments.data?.items ?? []).map((department) => ({
    value: String(department.departmentId),
    label: `${department.departmentCode} – ${department.departmentName}`,
  }));
  if (current && !options.some((option) => option.value === current.value)) options.unshift(current);

  const change = (field: keyof Values) => (event: { target: { value: string } }) =>
    setValues((previous) => ({ ...previous, [field]: event.target.value }));

  function submit(event: FormEvent) {
    event.preventDefault();
    const capacity = parseDecimal(values.capacity);
    const hourlyRate = parseDecimal(values.hourlyRate);
    const found: Partial<Record<keyof Values, string>> = {};
    if (!values.code.trim()) found.code = t('shared:fields.required');
    if (!values.name.trim()) found.name = t('shared:fields.required');
    if (!values.departmentId) found.departmentId = t('shared:fields.required');
    if (capacity === null) found.capacity = t('shared:fields.required');
    else if (Number.isNaN(capacity)) found.capacity = t('shared:fields.number');
    if (hourlyRate !== null && Number.isNaN(hourlyRate)) found.hourlyRate = t('shared:fields.number');
    setErrors(found);
    if (Object.keys(found).length > 0) return;

    onSubmit({
      workCenterCode: values.code.trim(),
      workCenterName: values.name.trim(),
      departmentId: Number(values.departmentId),
      capacityHoursPerDay: capacity!,
      hourlyRate,
    });
  }

  // Our own check first, then the API's message for the same field.
  const api = save.fieldErrors;
  return (
    <form className="ui-card ui-stack" onSubmit={submit} noValidate>
      <fieldset disabled={save.locked} className="ui-form">
        <TextField
          label={t('manufacturing:workCenters.fields.code')}
          hint={t('manufacturing:workCenters.fields.codeHint')}
          value={values.code}
          onChange={change('code')}
          maxLength={15}
          error={errors.code ?? api.workCenterCode}
        />
        <TextField
          label={t('manufacturing:workCenters.fields.name')}
          value={values.name}
          onChange={change('name')}
          maxLength={100}
          error={errors.name ?? api.workCenterName}
        />
        <SelectField
          label={t('manufacturing:workCenters.fields.department')}
          value={values.departmentId}
          onChange={change('departmentId')}
          options={options}
          placeholder={t('manufacturing:workCenters.fields.chooseDepartment')}
          error={errors.departmentId ?? api.departmentId}
        />
        <NumberField
          label={t('manufacturing:workCenters.fields.capacity')}
          value={values.capacity}
          onChange={change('capacity')}
          error={errors.capacity ?? api.capacityHoursPerDay}
        />
        <NumberField
          label={t('manufacturing:workCenters.fields.hourlyRate')}
          value={values.hourlyRate}
          onChange={change('hourlyRate')}
          optional
          error={errors.hourlyRate ?? api.hourlyRate}
        />
      </fieldset>
      <SaveBar save={save}>
        <Button type="submit" variant="primary" disabled={save.locked}>
          {submitLabel}
        </Button>
      </SaveBar>
    </form>
  );
}
