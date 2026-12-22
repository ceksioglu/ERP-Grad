import { useQuery } from '@tanstack/react-query';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Navigate } from 'react-router';
import { api, read } from '@/shared/api/client';
import type { components } from '@/shared/api/generated/schema';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import {
  Button,
  DateField,
  LinkButton,
  Message,
  PageHeader,
  QueryView,
  SaveBar,
  Section,
  SelectField,
} from '@/shared/ui';
import { assignmentKeys, useAssignmentOptions } from '../assignment-history/queries';

type Choice = components['schemas']['RehireChoice'];
type Saved = components['schemas']['EmploymentSaved'];
const choicesKey = ['hr', 'employment', 'rehire-options'] as const;
const refresh = [['hr', 'employment'], assignmentKeys.all, ['core', 'employees']];
const choiceKey = (choice: Choice) => `${choice.employeeId}:${choice.leftOn}`;

export function RehirePage() {
  return useCan('Write.HR') ? <RehireForm /> : <Navigate to="/" replace />;
}

function RehireForm() {
  const { t } = useTranslation('hr');
  const format = useFormat();
  const [selected, setSelected] = useState('');
  const [date, setDate] = useState('');
  const [saved, setSaved] = useState<Saved>();
  const [savedName, setSavedName] = useState('');
  const choices = useQuery({
    queryKey: choicesKey,
    queryFn: ({ signal }) => read((signal) => api.GET('/api/hr/employments/rehire-options', { signal }), signal),
  });
  const options = useAssignmentOptions();
  const save = useSave<Saved>({
    id: 'hr.employment.rehire',
    refresh,
    onSaved: (result) => {
      setSaved(result);
      setSavedName(former ? `${former.firstName} ${former.lastName}` : '');
    },
  });
  const { refetch } = choices;
  const refusal = save.problem;
  useEffect(() => {
    if (refusal?.status === 409) void refetch();
  }, [refusal, refetch]);
  const pendingId = Number(save.pending?.params?.path?.employeeId) || undefined;
  const pendingDate = (save.pending?.body as components['schemas']['RehireRequest'] | undefined)?.hiredOn;
  const former = choices.data?.find((choice) => choiceKey(choice) === selected);
  const today = options.data?.today;
  const fresh =
    choices.isSuccess && options.isSuccess && choices.fetchStatus === 'idle' && options.fetchStatus === 'idle';
  const dateError =
    date && former && date <= former.leftOn
      ? t('rehire.dateAfter', { date: format.date(former.leftOn) })
      : date && today && date > today
        ? t('hire.dateInFuture')
        : undefined;
  const blocked = save.locked || !!saved;
  const canSubmit = !blocked && fresh && !!former && !!date && !dateError && !!today;
  const assignmentReady =
    saved &&
    options.isSuccess &&
    options.fetchStatus === 'idle' &&
    options.data.historyEmployees.some(
      (employee) => employee.id === saved.employeeId && employee.code === saved.employeeNo,
    );

  const savedEmployee = options.data?.historyEmployees.find(
    (employee) => employee.id === saved?.employeeId && employee.code === saved.employeeNo,
  );
  const name = savedName || savedEmployee?.label || '';
  const displaySelection = pendingId ? `pending:${pendingId}` : former ? selected : '';

  return (
    <div className="ui-stack">
      <PageHeader title={t('rehire.title')} description={t('rehire.description')} />
      <Section title={t('rehire.details')}>
        <form
          className="ui-stack"
          onSubmit={(event) => {
            event.preventDefault();
            if (!canSubmit || !former) return;
            void save.save(
              saveRequest('post', '/api/hr/employments/{employeeId}/rehire', {
                params: { path: { employeeId: former.employeeId } },
                body: { hiredOn: date },
              }),
            );
          }}
        >
          <QueryView query={choices}>
            {(people) => (people.length === 0 && !blocked ? <Message tone="info">{t('rehire.empty')}</Message> : null)}
          </QueryView>
          <QueryView query={options}>{() => null}</QueryView>
          <div className="ui-filters">
            <SelectField
              label={t('rehire.employee')}
              value={displaySelection}
              onChange={(event) => {
                setSelected(event.currentTarget.value);
                setDate(today ?? '');
                save.reset();
              }}
              disabled={blocked || !fresh}
              required
              placeholder={t('rehire.choose')}
              options={[
                ...(pendingId
                  ? [{ value: displaySelection, label: t('rehire.pendingEmployee', { id: pendingId }) }]
                  : []),
                ...(choices.data ?? []).map((choice) => ({
                  value: choiceKey(choice),
                  label: `${choice.employeeNo} – ${choice.firstName} ${choice.lastName}`,
                })),
              ]}
            />
            <DateField
              label={t('rehire.date')}
              value={pendingDate ?? date}
              max={today}
              required
              disabled={blocked || !fresh || !former}
              hint={former ? t('rehire.previous', { date: format.date(former.leftOn) }) : undefined}
              error={save.locked ? undefined : (dateError ?? save.fieldErrors.hiredOn)}
              onChange={(event) => setDate(event.currentTarget.value)}
            />
          </div>
          {selected && !former && !blocked && choices.isSuccess && <Message tone="info">{t('rehire.stale')}</Message>}
          <SaveBar save={save}>
            {!saved && (
              <Button type="submit" variant="primary" disabled={!canSubmit}>
                {t('rehire.save')}
              </Button>
            )}
          </SaveBar>
        </form>
        {saved && (
          <div className="ui-stack">
            <Message tone="success">
              {name
                ? t('rehire.confirmed', { no: saved.employeeNo, name, day: format.date(saved.hiredOn) })
                : t('rehire.confirmedWithoutName', { no: saved.employeeNo, day: format.date(saved.hiredOn) })}
            </Message>
            <div className="ui-row">
              {assignmentReady && (
                <LinkButton to={`/hr/assignment-history?employeeId=${saved.employeeId}`}>
                  {t('hire.openAssignments')}
                </LinkButton>
              )}
              <Button
                onClick={() => {
                  setSelected('');
                  setDate('');
                  setSaved(undefined);
                  setSavedName('');
                  save.reset();
                }}
              >
                {t('rehire.another')}
              </Button>
            </div>
          </div>
        )}
      </Section>
    </div>
  );
}
