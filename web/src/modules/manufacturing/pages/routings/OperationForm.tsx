import { useId, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { Save } from '@/shared/api/saves';
import { parseDecimal } from '@/shared/format';
import { Button, Dialog, NumberField, SaveBar, SelectField, TextField, type SelectOption } from '@/shared/ui';
import { useActiveWorkCenters } from './queries';
import type { Operation, OperationRequest, OperationValues } from './values';

/**
 * A routing step in a dialog: its number, what's done, where, and its minutes. An empty number takes the next ten
 * (10, 20, 30, …). The work centres offered are the active ones; the API checks again, and its refusal shows here.
 */
export function OperationForm({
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
  initial: OperationValues;
  /** The saved step, so its work centre is listed even once retired. */
  current?: Operation;
  save: Save<unknown>;
  /** Something else about the routing isn't settled, or it is being read again. Typing goes on; sending waits. */
  blocked: boolean;
  submitLabel: string;
  onSubmit: (request: OperationRequest) => void;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const formId = useId();
  const [values, setValues] = useState(initial);
  const [errors, setErrors] = useState<Partial<Record<keyof OperationValues, string>>>({});
  const workCenters = useActiveWorkCenters();

  const options: SelectOption[] = (workCenters.data?.items ?? []).map((center) => ({
    value: String(center.workCenterId),
    label: `${center.workCenterCode} – ${center.workCenterName}`,
  }));
  if (current && !options.some((option) => option.value === String(current.workCenterId))) {
    options.unshift({
      value: String(current.workCenterId),
      label: `${current.workCenterCode} – ${current.workCenterName}`,
    });
  }

  const change = (field: keyof OperationValues) => (event: { target: { value: string } }) =>
    setValues((previous) => ({ ...previous, [field]: event.target.value }));

  function submit(event: FormEvent) {
    event.preventDefault();
    if (blocked) return; // Enter in a field
    const operationNo = values.operationNo.trim();
    const setup = parseDecimal(values.setupMinutes);
    const run = parseDecimal(values.runMinutes);
    const found: Partial<Record<keyof OperationValues, string>> = {};
    if (operationNo !== '' && !/^\d+$/.test(operationNo)) found.operationNo = t('shared:fields.number');
    if (!values.name.trim()) found.name = t('shared:fields.required');
    if (!values.workCenterId) found.workCenterId = t('shared:fields.required');
    if (setup !== null && Number.isNaN(setup)) found.setupMinutes = t('shared:fields.number');
    if (run === null) found.runMinutes = t('shared:fields.required');
    else if (Number.isNaN(run)) found.runMinutes = t('shared:fields.number');
    setErrors(found);
    if (Object.keys(found).length > 0) return;
    onSubmit({
      operationNo: operationNo === '' ? null : Number(operationNo),
      operationName: values.name.trim(),
      workCenterId: Number(values.workCenterId),
      setupMinutes: setup ?? 0,
      runMinutesPerUnit: run,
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
          <TextField
            label={t('manufacturing:routings.operations.no')}
            hint={
              current
                ? t('manufacturing:routings.operations.noChangeHint')
                : t('manufacturing:routings.operations.noHint')
            }
            optional
            inputMode="numeric"
            value={values.operationNo}
            onChange={change('operationNo')}
            error={errors.operationNo ?? api.operationNo}
          />
          <TextField
            label={t('manufacturing:routings.operations.name')}
            hint={t('manufacturing:routings.operations.nameHint')}
            maxLength={100}
            value={values.name}
            onChange={change('name')}
            error={errors.name ?? api.operationName}
          />
          <SelectField
            label={t('manufacturing:routings.operations.workCenter')}
            value={values.workCenterId}
            onChange={change('workCenterId')}
            options={options}
            placeholder={t('manufacturing:routings.operations.chooseWorkCenter')}
            error={errors.workCenterId ?? api.workCenterId}
          />
          <NumberField
            label={t('manufacturing:routings.operations.setup')}
            hint={t('manufacturing:routings.operations.setupHint')}
            optional
            value={values.setupMinutes}
            onChange={change('setupMinutes')}
            error={errors.setupMinutes ?? api.setupMinutes}
          />
          <NumberField
            label={t('manufacturing:routings.operations.run')}
            hint={t('manufacturing:routings.operations.runHint')}
            value={values.runMinutes}
            onChange={change('runMinutes')}
            error={errors.runMinutes ?? api.runMinutesPerUnit}
          />
        </fieldset>
        <SaveBar save={save} />
      </form>
    </Dialog>
  );
}
