import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { Save } from '@/shared/api/saves';
import { Button, SaveBar, SelectField, TextField, type SelectOption } from '@/shared/ui';
import { orNull } from '../../optional-text';
import { useAllDepartments } from './queries';
import { possibleParents, type DepartmentRequest, type Values } from './values';

/**
 * A department's fields, for a new one and for changes. The API checks everything again; this catches the empty
 * fields, and the parent list leaves out the department itself and those below it.
 */
export function DepartmentForm({
  initial,
  departmentId,
  save,
  blocked = false,
  submitLabel,
  onSubmit,
}: {
  initial: Values;
  /** The department being changed; none for a new one. */
  departmentId?: number;
  save: Save<unknown>;
  /** Something else about it isn't settled, or it is being read again. Typing goes on; sending waits. */
  blocked?: boolean;
  submitLabel: string;
  onSubmit: (request: DepartmentRequest) => void;
}) {
  const { t } = useTranslation();
  const departments = useAllDepartments();
  const [values, setValues] = useState(initial);
  const [errors, setErrors] = useState<Partial<Record<keyof Values, string>>>({});

  // Active departments, and the saved parent even when it has been retired since.
  const parents: SelectOption[] = possibleParents(departments.data?.items ?? [], departmentId)
    .filter((department) => department.isActive || String(department.departmentId) === initial.parentId)
    .map((department) => ({
      value: String(department.departmentId),
      label: `${department.departmentCode} – ${department.departmentName}`,
    }));

  const change = (field: keyof Values) => (event: { target: { value: string } }) =>
    setValues((previous) => ({ ...previous, [field]: event.target.value }));

  function submit(event: FormEvent) {
    event.preventDefault();
    if (blocked) return; // Enter in a field
    const found: Partial<Record<keyof Values, string>> = {};
    if (!values.code.trim()) found.code = t('shared:fields.required');
    if (!values.name.trim()) found.name = t('shared:fields.required');
    setErrors(found);
    if (Object.keys(found).length > 0) return;

    onSubmit({
      departmentCode: values.code.trim(),
      departmentName: values.name.trim(),
      description: orNull(values.description),
      location: orNull(values.location),
      parentDepartmentId: values.parentId ? Number(values.parentId) : null,
    });
  }

  // Our own check first, then the API's message for the same field.
  const api = save.fieldErrors;
  return (
    <form className="ui-card ui-stack" onSubmit={submit} noValidate>
      <fieldset disabled={save.locked} className="ui-form">
        <TextField
          label={t('core:departments.fields.code')}
          hint={t('core:departments.fields.codeHint')}
          value={values.code}
          onChange={change('code')}
          maxLength={10}
          error={errors.code ?? api.departmentCode}
        />
        <TextField
          label={t('core:departments.fields.name')}
          value={values.name}
          onChange={change('name')}
          maxLength={100}
          error={errors.name ?? api.departmentName}
        />
        <SelectField
          label={t('core:departments.fields.parent')}
          value={values.parentId}
          onChange={change('parentId')}
          options={parents}
          placeholder={t('core:departments.fields.noParent')}
          optional
          error={api.parentDepartmentId}
        />
        <TextField
          label={t('core:departments.fields.location')}
          hint={t('core:departments.fields.locationHint')}
          value={values.location}
          onChange={change('location')}
          maxLength={100}
          optional
          error={api.location}
        />
        <TextField
          label={t('core:departments.fields.description')}
          value={values.description}
          onChange={change('description')}
          optional
          error={api.description}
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
