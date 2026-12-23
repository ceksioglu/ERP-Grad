import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Navigate } from 'react-router';
import { api, read, withTimeout } from '@/shared/api/client';
import type { components } from '@/shared/api/generated/schema';
import { fieldErrors, toProblem, type Problem } from '@/shared/api/problems';
import { useCan } from '@/shared/api/session';
import { sessionStore } from '@/shared/api/session-store';
import {
  Button,
  ConfirmButton,
  Dialog,
  Message,
  PageHeader,
  ProblemMessage,
  QueryView,
  Section,
  TextField,
} from '@/shared/ui';

type Employee = components['schemas']['EmployeeView'];
const people = ['core', 'employees'] as const;
type FindGuard = 'clean' | 'dirty' | 'locked';

export function EmployeeDetailsPage() {
  const canEdit = useCan('Write.HR');
  const { t } = useTranslation('hr');
  const [text, setText] = useState('');
  const [search, setSearch] = useState('');
  const [employeeId, setEmployeeId] = useState<number>();
  const [findGuard, setFindGuard] = useState<FindGuard>('clean');
  const [asking, setAsking] = useState<string>();
  function find(term: string) {
    setAsking(undefined);
    setEmployeeId(undefined);
    setSearch(term);
  }
  const results = useQuery({
    queryKey: [...people, 'hr-details-search', search],
    enabled: canEdit && !!search,
    queryFn: ({ signal }) =>
      read(
        (signal) =>
          api.GET('/api/employees', { params: { query: { search, pageSize: 25, includeInactive: true } }, signal }),
        signal,
      ),
  });
  if (!canEdit) return <Navigate to="/" replace />;

  return (
    <div className="ui-stack">
      <PageHeader title={t('employeeDetails.title')} description={t('employeeDetails.description')} />
      <Section title={t('employeeDetails.find')}>
        <form
          className="ui-filters"
          onSubmit={(event) => {
            event.preventDefault();
            const term = text.trim();
            if (!term || asking || findGuard === 'locked') return;
            if (findGuard === 'dirty') setAsking(term);
            else find(term);
          }}
        >
          <TextField label={t('employeeDetails.search')} value={text} onChange={(e) => setText(e.target.value)} />
          <Button type="submit" disabled={!text.trim() || findGuard === 'locked'}>
            {t('employeeDetails.find')}
          </Button>
        </form>
        {search && !employeeId && (
          <QueryView query={results} isEmpty={(result) => result.items.length === 0}>
            {(result) => (
              <ul>
                {result.items.map((employee) => (
                  <li key={employee.employeeId}>
                    <Button onClick={() => setEmployeeId(employee.employeeId)}>
                      {employee.employeeNo} · {employee.firstName} {employee.lastName}
                    </Button>
                  </li>
                ))}
              </ul>
            )}
          </QueryView>
        )}
      </Section>
      {employeeId && <SelectedEmployee key={employeeId} id={employeeId} onFindGuard={setFindGuard} />}
      {asking && (
        <Dialog
          title={t('employeeDetails.findDiscardTitle')}
          onClose={() => setAsking(undefined)}
          actions={
            <>
              <Button onClick={() => setAsking(undefined)}>{t('shared:actions.cancel')}</Button>
              <Button disabled={findGuard === 'locked'} onClick={() => find(asking)}>
                {t('employeeDetails.findDiscardConfirm')}
              </Button>
            </>
          }
        >
          {t('employeeDetails.findDiscardMessage')}
        </Dialog>
      )}
    </div>
  );
}

function SelectedEmployee({ id, onFindGuard }: { id: number; onFindGuard: (guard: FindGuard) => void }) {
  const { t } = useTranslation('hr');
  const [revision, setRevision] = useState(0);
  const query = useQuery({
    queryKey: [...people, 'hr-details', id, revision],
    gcTime: 0,
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/employees/{id}', { params: { path: { id } }, signal }), signal),
  });
  return (
    <Section title={t('employeeDetails.details')}>
      <QueryView query={query}>
        {(employee) => (
          <EditForm
            key={revision}
            employee={employee}
            onReload={() => setRevision((n) => n + 1)}
            onFindGuard={onFindGuard}
          />
        )}
      </QueryView>
    </Section>
  );
}

function EditForm({
  employee,
  onReload,
  onFindGuard,
}: {
  employee: Employee;
  onReload: () => void;
  onFindGuard: (guard: FindGuard) => void;
}) {
  const { t } = useTranslation('hr');
  const client = useQueryClient();
  const [snapshot] = useState(() => ({
    firstName: employee.firstName,
    lastName: employee.lastName,
    email: employee.email,
    phone: employee.phone,
  }));
  const [values, setValues] = useState({
    firstName: employee.firstName,
    lastName: employee.lastName,
    email: employee.email ?? '',
    phone: employee.phone ?? '',
  });
  const [state, setState] = useState<'idle' | 'saving' | 'saved' | 'verify'>('idle');
  const [problem, setProblem] = useState<Problem | null>(null);
  const sending = useRef(false);
  const mounted = useRef(false);
  const [loadedToken] = useState(() => sessionStore.token());
  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);
  const errors = fieldErrors(problem);
  const fields = ['firstName', 'lastName', 'email', 'phone'] as const;

  const dirty = state !== 'saved' && fields.some((field) => values[field] !== (snapshot[field] ?? ''));
  const findGuard: FindGuard = state === 'saving' || state === 'verify' ? 'locked' : dirty ? 'dirty' : 'clean';
  useEffect(() => {
    onFindGuard(findGuard);
    return () => onFindGuard('clean');
  }, [findGuard, onFindGuard]);

  async function save() {
    if (sending.current || state !== 'idle' || !values.firstName.trim() || !values.lastName.trim()) return;
    const token = loadedToken;
    const isCurrent = () => mounted.current && sessionStore.token() === token;
    if (!token || !isCurrent()) return;
    sending.current = true;
    setState('saving');
    setProblem(null);
    const timer = withTimeout();
    try {
      const { response, error } = await api.PUT('/api/hr/employees/{employeeId}/details', {
        params: { path: { employeeId: employee.employeeId } },
        headers: { Authorization: `Bearer ${token}` },
        body: {
          expected: snapshot,
          firstName: values.firstName.trim(),
          lastName: values.lastName.trim(),
          email: values.email.trim() || null,
          phone: values.phone.trim() || null,
        },
        signal: timer.signal,
      });
      if (!isCurrent()) return;
      if (!response.ok) {
        if (response.status === 403) {
          setProblem({ ...toProblem(response.status, error), title: t('employeeDetails.forbidden') });
          setState('idle');
        } else if (![400, 404, 409, 422].includes(response.status)) {
          setState('verify');
        } else {
          const next = toProblem(response.status, error);
          setProblem(next);
          setState(next.code === 'employee_details_changed' ? 'verify' : 'idle');
        }
        return;
      }
      setState('saved');
      void client.invalidateQueries({ queryKey: people });
      void client.invalidateQueries({ queryKey: ['hr'], refetchType: 'none' });
    } catch {
      if (isCurrent()) setState('verify');
    } finally {
      timer.done();
      sending.current = false;
    }
  }

  return (
    <form
      className="ui-stack"
      onSubmit={(e) => {
        e.preventDefault();
        void save();
      }}
    >
      <p>{employee.employeeNo}</p>
      <p>{t(employee.isActive ? 'employeeDetails.active' : 'employeeDetails.inactive')}</p>
      <div className="ui-filters">
        {fields.map((field, i) => (
          <TextField
            key={field}
            label={t('employeeDetails.' + field)}
            value={values[field]}
            disabled={state !== 'idle'}
            inputMode={field === 'email' ? 'email' : field === 'phone' ? 'tel' : 'text'}
            required={i < 2}
            maxLength={[50, 50, 120, 20][i]}
            autoComplete="off"
            error={errors[field]}
            onChange={(e) => setValues((prior) => ({ ...prior, [field]: e.target.value }))}
          />
        ))}
      </div>
      {problem && <ProblemMessage problem={problem} />}
      {state === 'saved' && <Message tone="success">{t('employeeDetails.saved')}</Message>}
      {state === 'verify' && !problem && <Message tone="warning">{t('employeeDetails.verify')}</Message>}
      <div className="ui-actions">
        <Button type="submit" busy={state === 'saving'} disabled={state !== 'idle'}>
          {t('employeeDetails.save')}
        </Button>
        {dirty ? (
          <ConfirmButton
            title={t('employeeDetails.reloadTitle')}
            message={t('employeeDetails.reloadMessage')}
            confirmLabel={t('employeeDetails.reloadConfirm')}
            disabled={state === 'saving'}
            onConfirm={onReload}
          >
            {t('employeeDetails.reload')}
          </ConfirmButton>
        ) : (
          <Button onClick={onReload} disabled={state === 'saving'}>
            {t('employeeDetails.reload')}
          </Button>
        )}
      </div>
    </form>
  );
}
