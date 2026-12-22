import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Navigate, useNavigate } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { Button, DateField, PageHeader, SaveBar, SelectField, TextField } from '@/shared/ui';
import { emptyLine, readLines, type LineErrors, type LineValues } from '../../common/lines';
import { LinesEditor } from '../../common/LinesEditor';
import { purchasingKeys, useDepartments, type RequisitionRequest } from '../../common/queries';

const priorities = ['LOW', 'MEDIUM', 'HIGH', 'URGENT'];

/** A new requisition: who needs what by when. It starts as a draft, to be submitted and approved. */
export function NewRequisitionPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const format = useFormat();
  const canWrite = useCan('Write.Purchasing');
  const departments = useDepartments();
  const save = useSave({
    id: 'purchasing.requisition.new',
    refresh: [purchasingKeys.all],
    onSaved: (created: { requisitionId: number }) => void navigate(`../${created.requisitionId}`, { replace: true }),
  });
  const pending = save.pending?.body as RequisitionRequest | undefined;
  const [departmentId, setDepartmentId] = useState(pending?.departmentId ? String(pending.departmentId) : '');
  const [requiredBy, setRequiredBy] = useState(pending?.requiredBy ?? '');
  const [priority, setPriority] = useState(pending?.priority ?? 'MEDIUM');
  const [notes, setNotes] = useState(pending?.notes ?? '');
  const [lines, setLines] = useState<LineValues[]>(
    pending?.lines?.map((line) => ({
      itemId: String(line.itemId ?? ''),
      quantity: format.numberInput(line.quantity),
      price: format.numberInput(line.estimatedUnitCost),
    })) ?? [emptyLine],
  );
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [lineErrors, setLineErrors] = useState<LineErrors[]>([]);

  if (!canWrite) return <Navigate to=".." replace />;

  function submit(event: FormEvent) {
    event.preventDefault();
    const found: Record<string, string> = {};
    if (!departmentId) found.departmentId = t('shared:fields.required');
    if (!requiredBy) found.requiredBy = t('shared:fields.required');
    const read = readLines(lines, { required: t('shared:fields.required'), number: t('shared:fields.number') });
    setErrors(found);
    setLineErrors(read.errors);
    if (Object.keys(found).length > 0 || !read.lines) return;
    void save.save(
      saveRequest('post', '/api/purchase-requisitions', {
        body: {
          departmentId: Number(departmentId),
          requiredBy,
          priority,
          notes: notes.trim() || null,
          lines: read.lines.map((line) => ({
            itemId: line.itemId,
            quantity: line.quantity,
            estimatedUnitCost: line.price,
          })),
        },
      }),
    );
  }

  const api = save.fieldErrors;
  return (
    <div className="ui-stack">
      <PageHeader title={t('purchasing:requisitions.newTitle')} back=".." />
      <form className="ui-card ui-stack" onSubmit={submit} noValidate>
        <fieldset disabled={save.locked} className="ui-form">
          <SelectField
            label={t('purchasing:requisitions.fields.department')}
            value={departmentId}
            onChange={(event) => setDepartmentId(event.target.value)}
            placeholder={t('purchasing:requisitions.chooseDepartment')}
            options={(departments.data?.items ?? []).map((department) => ({
              value: String(department.departmentId),
              label: `${department.departmentCode} – ${department.departmentName}`,
            }))}
            error={errors.departmentId ?? api.departmentId}
          />
          <DateField
            label={t('purchasing:requisitions.fields.requiredBy')}
            value={requiredBy}
            onChange={(event) => setRequiredBy(event.target.value)}
            error={errors.requiredBy ?? api.requiredBy}
          />
          <SelectField
            label={t('purchasing:requisitions.fields.priority')}
            value={priority}
            onChange={(event) => setPriority(event.target.value)}
            options={priorities.map((code) => ({
              value: code,
              label: t(`purchasing:requisitions.priorities.${code}`),
            }))}
            error={api.priority}
          />
          <TextField
            label={t('purchasing:fields.notes')}
            value={notes}
            onChange={(event) => setNotes(event.target.value)}
            optional
            maxLength={2000}
            error={api.notes}
          />
        </fieldset>
        <fieldset disabled={save.locked}>
          <legend>{t('purchasing:lines.title')}</legend>
          <LinesEditor
            lines={lines}
            errors={lineErrors}
            priceLabel={t('purchasing:requisitions.fields.estimatedUnitCost')}
            onChange={setLines}
          />
        </fieldset>
        <SaveBar save={save}>
          <Button type="submit" variant="primary" disabled={save.locked}>
            {t('purchasing:requisitions.create')}
          </Button>
        </SaveBar>
      </form>
    </div>
  );
}
