import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { saveRequest, useSave } from '@/shared/api/saves';
import type { components } from '@/shared/api/generated/schema';
import { Button, DateField, QueryView, SaveBar, Section, SelectField } from '@/shared/ui';
import { assignmentLabel } from './seed-labels';
import { assignmentKeys, useAssignmentOptions, type AssignmentOptions } from './queries';

type Request = components['schemas']['AssignmentRequest'];
type Saved = components['schemas']['AssignmentSaved'];

const choices = (rows: readonly { id: number; label: string; code: string }[]) =>
  rows.map((row) => ({ value: String(row.id), label: `${row.code} · ${row.label}` }));

export function AssignmentForm({
  employee,
  options,
  optionsSettled,
  onSaved,
  startsOn,
  onDateChange,
}: {
  employee: AssignmentOptions['employees'][number];
  options: AssignmentOptions;
  optionsSettled: boolean;
  onSaved: (saved: Saved) => void;
  startsOn: string;
  onDateChange: (date: string) => void;
}) {
  const { t, i18n } = useTranslation('hr');
  const [department, setDepartment] = useState('');
  const [position, setPosition] = useState('');
  const [supervisor, setSupervisor] = useState('');
  const [reselect, setReselect] = useState(false);
  const save = useSave<Saved>({
    id: `hr.assignment.${employee.id}.new`,
    refresh: [assignmentKeys.all],
    onSaved,
  });

  const pending = save.pending?.body as Request | undefined;
  const date = pending?.startsOn ?? startsOn;
  const selectedDepartment = pending ? String(pending.departmentId) : department;
  const selectedPosition = pending ? String(pending.positionId) : position;
  const selectedSupervisor = pending ? String(pending.supervisorAssignmentId ?? 'none') : supervisor;
  const validDate = !!date && date >= employee.hiredOn && date <= options.today;
  const dated = useAssignmentOptions(validDate ? date : undefined, validDate);
  const fieldErrors = save.fieldErrors;
  const locked = save.locked;
  const supervisors = dated.data?.supervisors.filter((row) => row.employeeId !== employee.id) ?? [];
  const validSupervisor =
    selectedSupervisor === 'none' || supervisors.some((row) => String(row.id) === selectedSupervisor);
  const supervisorOptions = [{ value: 'none', label: t('assignmentHistory.noSupervisor') }, ...choices(supervisors)];
  if (pending?.supervisorAssignmentId && !validSupervisor) {
    supervisorOptions.push({
      value: String(pending.supervisorAssignmentId),
      label: `#${pending.supervisorAssignmentId}`,
    });
  }
  const canSave =
    optionsSettled &&
    validDate &&
    dated.isSuccess &&
    dated.fetchStatus === 'idle' &&
    validSupervisor &&
    options.departments.some((row) => String(row.id) === selectedDepartment) &&
    options.positions.some((row) => String(row.id) === selectedPosition);
  return (
    <Section title={t('assignmentHistory.newAssignment')}>
      <form
        className="ui-stack"
        onSubmit={(event) => {
          event.preventDefault();
          if (!canSave || locked) return;
          void save.save(
            saveRequest('post', '/api/hr/assignments', {
              params: {},

              body: {
                employeeId: employee.id,
                departmentId: Number(selectedDepartment),
                positionId: Number(selectedPosition),
                supervisorAssignmentId: selectedSupervisor === 'none' ? null : Number(selectedSupervisor),
                startsOn: date,
              },
            }),
          );
        }}
      >
        <div className="ui-filters">
          <DateField
            label={t('assignmentHistory.startsOn')}
            value={date}
            min={employee.hiredOn}
            max={options.today}
            disabled={locked}
            required
            error={fieldErrors.startsOn}
            onChange={(event) => {
              onDateChange(event.currentTarget.value);
              if (supervisor) setReselect(true);
              setSupervisor('');
            }}
          />
          <SelectField
            label={t('assignmentHistory.department')}
            value={selectedDepartment}
            options={choices(
              options.departments.map((row) => ({
                ...row,
                label: assignmentLabel('department', row.code, row.label, i18n.language),
              })),
            )}
            placeholder={t('assignmentHistory.choose')}
            disabled={locked}
            required
            error={fieldErrors.departmentId}
            onChange={(event) => setDepartment(event.currentTarget.value)}
          />
          <SelectField
            label={t('assignmentHistory.position')}
            value={selectedPosition}
            options={choices(
              options.positions.map((row) => ({
                ...row,
                label: assignmentLabel('position', row.code, row.label, i18n.language),
              })),
            )}
            placeholder={t('assignmentHistory.choose')}
            disabled={locked}
            required
            error={fieldErrors.positionId}
            onChange={(event) => setPosition(event.currentTarget.value)}
          />
          <SelectField
            label={t('assignmentHistory.supervisor')}
            value={selectedSupervisor}
            options={supervisorOptions}
            placeholder={t('assignmentHistory.choose')}
            disabled={locked || !validDate || !dated.isSuccess || dated.isFetching}
            required
            error={fieldErrors.supervisorAssignmentId}
            hint={reselect ? t('assignmentHistory.reselectSupervisor') : undefined}
            onChange={(event) => {
              setSupervisor(event.currentTarget.value);
              setReselect(false);
            }}
          />
        </div>
        {validDate && <QueryView query={dated}>{() => null}</QueryView>}
        <SaveBar save={save}>
          <Button type="submit" variant="primary" disabled={locked || !canSave}>
            {t('assignmentHistory.saveAssignment')}
          </Button>
        </SaveBar>
      </form>
    </Section>
  );
}
