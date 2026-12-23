import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { Navigate } from 'react-router';
import { api, read } from '@/shared/api/client';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import type { components } from '@/shared/api/generated/schema';
import { useFormat } from '@/shared/format';
import {
  Button,
  DataTable,
  Message,
  PageHeader,
  QueryView,
  SaveBar,
  Section,
  SelectField,
  type Column,
} from '@/shared/ui';
import { assignmentKeys, useAssignmentOptions } from '../assignment-history/queries';

type Period = components['schemas']['EmploymentPeriod'];
type Event = components['schemas']['EmploymentStatusEventView'];
type Request = components['schemas']['EmploymentStatusRequest'];
type Target = 'ACTIVE' | 'ON_LEAVE' | 'SUSPENDED';
const reports = ['hr', 'employment'] as const;
const refresh = [reports, assignmentKeys.all, ['core', 'employees']];
const pageSize = 20;

function actions(period?: Period): Target[] {
  if (period?.status === 'ACTIVE') return ['ON_LEAVE', 'SUSPENDED'];
  if (period?.status === 'ON_LEAVE' || period?.status === 'SUSPENDED') return ['ACTIVE'];
  return [];
}

export function EmploymentStatusPage() {
  const allowed = useCan('Write.HR');
  return allowed ? <StatusForm /> : <Navigate to="/" replace />;
}

function StatusForm() {
  const { t } = useTranslation('hr');
  const { t: shared } = useTranslation('shared');
  const format = useFormat();
  const employees = useAssignmentOptions();
  const [selected, setSelected] = useState(0);
  const [page, setPage] = useState(1);
  const [draft, setDraft] = useState<Request>();
  const [needsReview, setNeedsReview] = useState(false);
  const save = useSave<Period>({
    id: 'hr.employment.status',
    refresh,
    onSaved: () => {
      setSelected(employeeId);
      setDraft(undefined);
      setPage(1);
    },
  });
  const pending = save.pending?.body as Request | undefined;
  const employeeId = Number(save.pending?.params?.path?.employeeId ?? selected);
  const history = useQuery({
    queryKey: [...reports, 'history', employeeId],
    queryFn: ({ signal }) =>
      read(
        (signal) => api.GET('/api/hr/employments/{employeeId}/history', { params: { path: { employeeId } }, signal }),
        signal,
      ),
    enabled: employeeId > 0,
  });
  const events = useQuery({
    queryKey: [...reports, 'status-history', employeeId, page],
    queryFn: ({ signal }) =>
      read(
        (signal) =>
          api.GET('/api/hr/employments/{employeeId}/status-history', {
            params: { path: { employeeId }, query: { page, pageSize } },
            signal,
          }),
        signal,
      ),
    enabled: employeeId > 0,
  });
  const open = history.data?.find((period) => period.leftOn == null);
  const permitted = open && employees.data && open.hiredOn <= employees.data.today ? actions(open) : [];
  const settled =
    history.isSuccess && employees.isSuccess && history.fetchStatus === 'idle' && employees.fetchStatus === 'idle';
  const matches =
    !!draft &&
    !!open &&
    draft.expectedEmploymentId === open.employmentId &&
    draft.expectedStatus === open.status &&
    draft.expectedStatusEventId === open.statusEventId &&
    permitted.some((target) => target === draft.status);
  const stale = needsReview || save.problem?.code === 'employment_status_stale' || (!!draft && settled && !matches);
  const recover = async () => {
    setDraft(undefined);
    setNeedsReview(true);
    save.reset();
    const [periods, options] = await Promise.all([history.refetch(), employees.refetch()]);
    if (periods.isSuccess && options.isSuccess) setNeedsReview(false);
  };
  const labels = (status: string) => t('employmentStatus.' + status);
  const reasons: readonly string[] = ['RESIGNED', 'RETIRED', 'TERMINATED', 'OTHER'];
  const periodColumns: Column<Period>[] = [
    { key: 'employmentId', header: t('employmentStatus.period'), cell: (period) => String(period.employmentId) },
    { key: 'status', header: t('employmentStatus.status'), cell: (period) => labels(period.status) },
    {
      key: 'hiredOn',
      header: t('employmentStatus.hiredOn'),
      cell: (period) => format.date(period.hiredOn),
      nowrap: true,
    },
    {
      key: 'leftOn',
      header: t('employmentStatus.leftOn'),
      cell: (period) => (period.leftOn ? format.date(period.leftOn) : t('employmentStatus.openPeriod')),
      nowrap: true,
    },
    {
      key: 'leavingReason',
      header: t('employmentStatus.leavingReason'),
      cell: (period) =>
        period.leftOn && period.leavingReason && reasons.includes(period.leavingReason)
          ? t('separation.reasons.' + period.leavingReason)
          : '—',
    },
  ];
  const columns: Column<Event>[] = [
    { key: 'statusEventId', header: t('employmentStatus.event'), cell: (event) => String(event.statusEventId) },
    { key: 'employmentId', header: t('employmentStatus.period'), cell: (event) => String(event.employmentId) },
    { key: 'previousStatus', header: t('employmentStatus.from'), cell: (event) => labels(event.previousStatus) },
    { key: 'newStatus', header: t('employmentStatus.to'), cell: (event) => labels(event.newStatus) },
    { key: 'occurredAt', header: t('employmentStatus.time'), cell: (event) => format.dateTime(event.occurredAt) },
    { key: 'actorEmployeeNo', header: t('employmentStatus.actor'), cell: (event) => event.actorEmployeeNo },
  ];

  return (
    <div className="ui-stack">
      <PageHeader title={t('employmentStatus.title')} description={t('employmentStatus.description')} />
      <Section title={t('employmentStatus.current')}>
        <form
          className="ui-stack"
          onSubmit={(event) => {
            event.preventDefault();
            if (
              !draft ||
              !employeeId ||
              !settled ||
              !matches ||
              stale ||
              save.locked ||
              save.status === 'refreshFailed'
            )
              return;
            void save.save(
              saveRequest('post', '/api/hr/employments/{employeeId}/status', {
                params: { path: { employeeId } },
                body: draft,
              }),
            );
          }}
        >
          <QueryView query={employees} keepDataOnTransientError>
            {(options) => (
              <SelectField
                label={t('employmentStatus.employee')}
                value={employeeId ? String(employeeId) : ''}
                placeholder={t('employmentStatus.selectEmployee')}
                disabled={save.locked}
                options={options.historyEmployees.map((person) => ({
                  value: String(person.id),
                  label: person.code + ' · ' + person.label,
                }))}
                onChange={(event) => {
                  setSelected(Number(event.target.value));
                  setDraft(undefined);
                  setPage(1);
                  setNeedsReview(false);
                  save.reset();
                }}
              />
            )}
          </QueryView>
          {pending && (
            <Message tone="warning">
              {t('employmentStatus.pendingFor', { id: employeeId, status: labels(pending.status) })}
            </Message>
          )}
          {employeeId > 0 && (
            <QueryView query={history}>
              {() =>
                open ? (
                  <div className="ui-stack">
                    <p>
                      {t('employmentStatus.summary', {
                        id: open.employmentId,
                        status: open.statusLabel || labels(open.status),
                        date: format.date(open.hiredOn),
                      })}
                    </p>
                    {permitted.length ? (
                      <SelectField
                        label={t('employmentStatus.action')}
                        value={pending?.status ?? (matches ? draft?.status : '') ?? ''}
                        placeholder={t('employmentStatus.selectAction')}
                        disabled={!settled || stale || save.locked || save.status === 'refreshFailed'}
                        options={permitted.map((target) => ({
                          value: target,
                          label: t('employmentStatus.action' + target),
                        }))}
                        onChange={(event) => {
                          const status = permitted.find((target) => target === event.target.value);
                          setDraft(
                            status
                              ? {
                                  status,
                                  expectedEmploymentId: open.employmentId,
                                  expectedStatus: open.status,
                                  expectedStatusEventId: open.statusEventId,
                                }
                              : undefined,
                          );
                          save.reset();
                        }}
                      />
                    ) : (
                      <p role="status">{t('employmentStatus.unavailable')}</p>
                    )}
                  </div>
                ) : (
                  <p role="status">{t('employmentStatus.noOpen')}</p>
                )
              }
            </QueryView>
          )}
          {stale && (
            <Message
              tone="warning"
              action={
                <Button onClick={() => void recover()} busy={history.isFetching}>
                  {shared('actions.refresh')}
                </Button>
              }
            >
              {t('employmentStatus.stale')}
            </Message>
          )}
          <SaveBar save={save}>
            {permitted.length > 0 && (
              <Button
                type="submit"
                variant="primary"
                disabled={!settled || !matches || stale || save.locked || save.status === 'refreshFailed'}
              >
                {t('employmentStatus.save')}
              </Button>
            )}
          </SaveBar>
        </form>
      </Section>
      {employeeId > 0 && (
        <Section title={t('employmentStatus.periods')}>
          <QueryView query={history} isEmpty={(data) => !data.length} empty={t('employmentStatus.noPeriods')}>
            {(data) => (
              <DataTable
                caption={t('employmentStatus.periods')}
                columns={periodColumns}
                rows={data}
                rowKey={(period) => period.employmentId}
              />
            )}
          </QueryView>
        </Section>
      )}
      {employeeId > 0 && (
        <Section title={t('employmentStatus.history')}>
          <QueryView query={events} isEmpty={(data) => !data.items.length} empty={t('employmentStatus.noEvents')}>
            {(data) => (
              <div className="ui-stack">
                <DataTable
                  caption={t('employmentStatus.history')}
                  columns={columns}
                  rows={data.items}
                  rowKey={(event) => event.statusEventId}
                />
                <div className="ui-row">
                  <Button disabled={page <= 1 || events.isFetching} onClick={() => setPage(page - 1)}>
                    {t('employmentStatus.previous')}
                  </Button>
                  <Button
                    disabled={page * pageSize >= data.total || events.isFetching}
                    onClick={() => setPage(page + 1)}
                  >
                    {t('employmentStatus.next')}
                  </Button>
                </div>
              </div>
            )}
          </QueryView>
        </Section>
      )}
    </div>
  );
}
