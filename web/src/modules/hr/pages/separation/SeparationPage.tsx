import { useQuery } from '@tanstack/react-query';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Navigate, useSearchParams } from 'react-router';
import { api, read } from '@/shared/api/client';
import type { components } from '@/shared/api/generated/schema';
import { saveRequest, useSave, type Save } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import {
  Button,
  CheckboxField,
  DateField,
  Message,
  PageHeader,
  QueryView,
  SaveBar,
  Section,
  SelectField,
} from '@/shared/ui';
import { assignmentKeys, useAssignmentOptions } from '../assignment-history/queries';

type Candidate = components['schemas']['SeparationChoice'];
type Request = components['schemas']['SeparationRequest'];
type Saved = components['schemas']['SeparationSaved'];
const reasons = ['RESIGNED', 'RETIRED', 'TERMINATED', 'OTHER'] as const;
const employmentKey = ['hr', 'employment'] as const;
const refresh = [employmentKey, assignmentKeys.all, ['core', 'employees']];

export function SeparationPage() {
  const allowed = useCan('Write.HR');
  return allowed ? <SeparationScreen /> : <Navigate to="/" replace />;
}

function SeparationScreen() {
  const { t } = useTranslation('hr');
  const [params, setParams] = useSearchParams();
  const id = Number(params.get('employeeId') ?? '');
  const [saved, setSaved] = useState<Saved>();
  const [savedLabel, setSavedLabel] = useState('');
  const save = useSave<Saved>({
    id: 'hr.employment.separation',
    refresh,
    onSaved: (result) => {
      setSaved(result);
      setSavedLabel(selected ? `${selected.employeeNo} · ${selected.employeeName}` : historyLabel);
    },
  });
  const pendingId = Number(save.pending?.params?.path?.employeeId);
  useEffect(() => {
    if (Number.isSafeInteger(pendingId) && pendingId > 0 && id !== pendingId) {
      setParams({ employeeId: String(pendingId) }, { replace: true });
    }
  }, [pendingId, id, setParams]);
  // A pending write belongs to its original employee, not the current address or selection.
  const employeeId =
    saved?.employeeId ??
    (Number.isSafeInteger(pendingId) && pendingId > 0 ? pendingId : undefined) ??
    (Number.isSafeInteger(id) && id > 0 ? id : undefined);
  const history = useAssignmentOptions();
  const employee = history.data?.historyEmployees.find((person) => person.id === employeeId);
  const historyLabel = employee ? `${employee.code} · ${employee.label}` : '';
  const options = useQuery({
    queryKey: [...employmentKey, 'separation-options'],
    queryFn: ({ signal }) => read((signal) => api.GET('/api/hr/employments/separation-options', { signal }), signal),
    refetchOnWindowFocus: 'always', // reconfirm a draft if the server day changed while the tab was away
  });
  const selected = options.data?.employees.find((employee) => employee.employeeId === employeeId);
  const candidates =
    options.data?.employees.map((employee) => ({
      value: String(employee.employeeId),
      label: `${employee.employeeNo} · ${employee.employeeName}`,
    })) ?? [];
  if (employeeId !== undefined && !selected)
    candidates.push({
      value: String(employeeId),
      label: historyLabel || savedLabel || t('separation.employeeId', { id: employeeId }),
    });

  return (
    <div className="ui-stack">
      <PageHeader title={t('separation.title')} description={t('separation.description')} />
      <Section title={t('separation.details')}>
        <QueryView query={options}>{() => null}</QueryView>
        {options.isSuccess && candidates.length === 0 && <Message tone="info">{t('separation.noCandidates')}</Message>}
        <SelectField
          label={t('separation.employee')}
          value={employeeId?.toString() ?? ''}
          options={candidates}
          placeholder={t('separation.choose')}
          disabled={save.locked || !candidates.length}
          onChange={(event) => {
            setSaved(undefined);
            setSavedLabel('');
            save.reset();
            setParams(event.currentTarget.value ? { employeeId: event.currentTarget.value } : {}, { replace: true });
          }}
        />
        {employeeId !== undefined && (
          <SeparationForm
            key={employeeId}
            employeeId={employeeId}
            candidate={selected}
            save={save}
            saved={saved}
            employeeLabel={savedLabel || historyLabel}
            today={options.data?.today}
            current={options.isSuccess && options.fetchStatus === 'idle'}
            reload={() => void options.refetch()}
          />
        )}
      </Section>
    </div>
  );
}

function SeparationForm({
  employeeId,
  candidate,
  save,
  saved,
  employeeLabel,
  today,
  current,
  reload,
}: {
  employeeId: number;
  candidate?: Candidate;
  save: Save<Saved>;
  saved?: Saved;
  employeeLabel: string;
  today?: string;
  current: boolean;
  reload: () => void;
}) {
  const { t } = useTranslation('hr');
  const format = useFormat();
  const [reason, setReason] = useState('');
  const [ack, setAck] = useState<{ key: string | null; changed: boolean }>({ key: null, changed: false });
  const pending = save.pending?.body as Request | undefined;
  const stale = save.problem?.code === 'employment_status_stale';
  const shownReason = pending?.reason ?? reason;
  const day = pending?.leftOn ?? today ?? '';
  // A refresh can change the eligibility snapshot while the form is still open.
  // Consent applies to the exact employee, period, status revision, date and reason reviewed.
  const ackKey =
    candidate && today && reason
      ? JSON.stringify([employeeId, candidate.employmentId, candidate.status, candidate.statusEventId, today, reason])
      : null;
  if (ack.key !== null && ack.key !== ackKey) setAck({ key: null, changed: true });
  const confirmed = ackKey !== null && ack.key === ackKey;
  const editable = Boolean(candidate && !saved && !save.locked);
  const canSave =
    current && editable && Boolean(day) && reasons.some((choice) => choice === reason) && confirmed && !stale;

  if (saved) {
    return (
      <div className="ui-stack">
        <Message tone="success">
          {employeeLabel
            ? t('separation.completed', { employee: employeeLabel, day: format.date(saved.leftOn) })
            : t('separation.completedWithoutName', { day: format.date(saved.leftOn) })}
        </Message>
        <SaveBar save={save} />
      </div>
    );
  }

  return (
    <form
      className="ui-stack"
      onSubmit={(event) => {
        event.preventDefault();
        if (!canSave || !candidate) return;
        void save.save(
          saveRequest('post', '/api/hr/employments/{employeeId}/separation', {
            params: { path: { employeeId } },
            body: {
              leftOn: day,
              reason,
              expectedEmploymentId: candidate.employmentId,
              expectedStatus: candidate.status,
              expectedStatusEventId: candidate.statusEventId,
            },
          }),
        );
      }}
    >
      {!candidate && current && !pending && <Message tone="info">{t('separation.candidateUnavailable')}</Message>}
      {candidate && <p>{t('separation.currentStatus', { status: candidate.statusLabel })}</p>}
      <div className="ui-filters">
        <DateField label={t('separation.leftOn')} value={day} hint={t('separation.todayOnly')} readOnly />
        <SelectField
          label={t('separation.reason')}
          value={shownReason}
          options={reasons.map((value) => ({ value, label: t(`separation.reasons.${value}`) }))}
          placeholder={t('separation.choose')}
          error={save.fieldErrors.reason}
          disabled={!editable}
          required
          onChange={(event) => {
            setReason(event.currentTarget.value);
            setAck({ key: null, changed: false });
          }}
        />
      </div>
      <CheckboxField
        label={t('separation.confirm')}
        checked={confirmed || Boolean(pending)}
        disabled={!editable}
        onChange={(event) => setAck({ key: event.currentTarget.checked ? ackKey : null, changed: false })}
      />
      {ack.changed && candidate && !pending && <Message tone="warning">{t('separation.reconfirm')}</Message>}
      <SaveBar save={save}>
        {stale ? (
          <Button
            disabled={!current}
            onClick={() => {
              setAck({ key: null, changed: false });
              save.reset();
              reload();
            }}
          >
            {t('separation.refresh')}
          </Button>
        ) : (
          <Button variant="danger" type="submit" disabled={!canSave}>
            {t('separation.save')}
          </Button>
        )}
      </SaveBar>
    </form>
  );
}
