import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Navigate } from 'react-router';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { saveRequest } from '@/shared/api/saves';
import { useHireSave } from './useHireSave';
import type { components } from '@/shared/api/generated/schema';
import {
  Button,
  DateField,
  LinkButton,
  Message,
  PageHeader,
  QueryView,
  SaveBar,
  Section,
  TextField,
} from '@/shared/ui';
import { assignmentKeys, useAssignmentOptions } from '../assignment-history/queries';

type Request = components['schemas']['HireRequest'];
type Saved = components['schemas']['EmploymentSaved'];
const empty = { firstName: '', lastName: '', email: '', phone: '', hiredOn: '' };
const refresh = [assignmentKeys.all, ['core', 'employees']];

export function HirePage() {
  const canHire = useCan('Write.HR');
  return canHire ? <HireForm /> : <Navigate to="/" replace />;
}

function HireForm() {
  const { t } = useTranslation('hr');
  const format = useFormat();
  const [draft, setDraft] = useState(empty);
  const [saved, setSaved] = useState<Saved>();
  const options = useAssignmentOptions();
  const [savedName, setSavedName] = useState('');
  const save = useHireSave({
    refresh,
    onSaved: (result) => {
      setSaved(result);
      setSavedName(`${form.firstName.trim()} ${form.lastName.trim()}`);
    },
  });
  const pending = save.pending?.body as Request | undefined;
  const form = pending ?? draft;
  const date = form.hiredOn ?? '';
  const dateError =
    date && date < '1950-01-01'
      ? t('hire.dateTooEarly')
      : options.data && date > options.data.today
        ? t('hire.dateInFuture')
        : undefined;
  const validDate = !!date && options.data !== undefined && !dateError;
  const disabled = save.locked || !!saved;
  const update = (key: keyof typeof empty, value: string) => setDraft((prior) => ({ ...prior, [key]: value }));
  const canOpenAssignment =
    saved &&
    options.isSuccess &&
    !options.isFetching &&
    options.data.historyEmployees.some(
      (employee) => employee.id === saved.employeeId && employee.code === saved.employeeNo,
    );

  return (
    <div className="ui-stack">
      <PageHeader title={t('hire.title')} description={t('hire.description')} />
      <Section title={t('hire.details')}>
        <form
          className="ui-stack"
          onSubmit={(event) => {
            event.preventDefault();
            const firstName = draft.firstName.trim();
            const lastName = draft.lastName.trim();
            if (disabled || !validDate || options.isFetching || !options.isSuccess || !firstName || !lastName) return;
            void save.save(
              saveRequest('post', '/api/hr/employments', {
                params: {},
                body: {
                  firstName,
                  lastName,
                  email: draft.email.trim() || null,
                  phone: draft.phone.trim() || null,
                  hiredOn: draft.hiredOn,
                },
              }),
            );
          }}
        >
          <div className="ui-filters">
            <TextField
              label={t('hire.firstName')}
              value={form.firstName}
              required
              maxLength={50}
              disabled={disabled}
              error={save.fieldErrors.firstName}
              onChange={(event) => update('firstName', event.currentTarget.value)}
            />
            <TextField
              label={t('hire.lastName')}
              value={form.lastName}
              required
              maxLength={50}
              disabled={disabled}
              error={save.fieldErrors.lastName}
              onChange={(event) => update('lastName', event.currentTarget.value)}
            />
            <TextField
              label={t('hire.email')}
              value={form.email ?? ''}
              optional
              inputMode="email"
              maxLength={120}
              disabled={disabled}
              error={save.fieldErrors.email}
              onChange={(event) => update('email', event.currentTarget.value)}
            />
            <TextField
              label={t('hire.phone')}
              value={form.phone ?? ''}
              optional
              inputMode="tel"
              maxLength={20}
              disabled={disabled}
              error={save.fieldErrors.phone}
              onChange={(event) => update('phone', event.currentTarget.value)}
            />
            <DateField
              label={t('hire.hiredOn')}
              value={date}
              min="1950-01-01"
              max={options.data?.today}
              required
              disabled={disabled}
              error={dateError ?? save.fieldErrors.hiredOn}
              onChange={(event) => update('hiredOn', event.currentTarget.value)}
            />
          </div>
          <QueryView query={options}>{() => null}</QueryView>
          {save.notice && save.notice !== 'checking' && (
            <Message tone="warning">{t(`hire.recovery.${save.notice}`)}</Message>
          )}
          <SaveBar save={save}>
            {!saved && (
              <Button
                type="submit"
                variant="primary"
                disabled={
                  disabled ||
                  !validDate ||
                  !options.isSuccess ||
                  options.isFetching ||
                  !draft.firstName.trim() ||
                  !draft.lastName.trim()
                }
              >
                {t(save.notice === 'reenter' || save.notice === 'mismatch' ? 'hire.recovery.save' : 'hire.save')}
              </Button>
            )}
          </SaveBar>
        </form>
        {saved && (
          <div className="ui-stack">
            <Message tone="success">
              {t('hire.confirmed', {
                employeeNo: saved.employeeNo,
                name: savedName,
                day: format.date(saved.hiredOn),
              })}
            </Message>
            <div className="ui-row">
              {canOpenAssignment && (
                <LinkButton to={`/hr/assignment-history?employeeId=${saved.employeeId}`}>
                  {t('hire.openAssignments')}
                </LinkButton>
              )}
              <Button
                onClick={() => {
                  setDraft(empty);
                  setSaved(undefined);
                  setSavedName('');
                  save.reset();
                }}
              >
                {t('hire.another')}
              </Button>
            </div>
          </div>
        )}
      </Section>
    </div>
  );
}
