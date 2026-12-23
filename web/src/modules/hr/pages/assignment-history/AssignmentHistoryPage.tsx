import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Navigate, useSearchParams } from 'react-router';
import { useFormat } from '@/shared/format';
import { useCan } from '@/shared/api/session';
import { Button, DataTable, PageHeader, QueryView, SelectField, type Column } from '@/shared/ui';
import {
  useAssignmentHistory,
  useAssignmentOptions,
  type AssignmentHistoryRow,
  type AssignmentOptions,
} from './queries';
import { AssignmentForm } from './AssignmentForm';
import { assignmentLabel } from './seed-labels';

export function AssignmentHistoryPage() {
  const { t } = useTranslation('hr');
  const [params, setParams] = useSearchParams();
  const [startsOn, setStartsOn] = useState<string>();
  const canAccess = useCan('Write.HR');
  const employeeOptions = useAssignmentOptions(undefined, canAccess);
  if (!canAccess) return <Navigate to="/" replace />;

  return (
    <div className="ui-stack">
      <PageHeader title={t('assignmentHistory.title')} description={t('assignmentHistory.description')} />
      <QueryView
        query={employeeOptions}
        keepDataOnTransientError
        isEmpty={(options) => options.historyEmployees.length === 0}
        empty={t('assignmentHistory.noEmployees')}
      >
        {(options) => {
          const employees = options.historyEmployees;
          const selected = employees.find((employee) => String(employee.id) === params.get('employeeId'));
          return (
            <div className="ui-stack">
              <div className="ui-filters">
                <SelectField
                  label={t('assignmentHistory.employee')}
                  value={selected ? String(selected.id) : ''}
                  placeholder={t('assignmentHistory.selectEmployee')}
                  options={employees.map((employee) => ({
                    value: String(employee.id),
                    label: `${employee.code} · ${employee.label}`,
                  }))}
                  onChange={(event) => {
                    const next = new URLSearchParams(params);
                    if (event.target.value) next.set('employeeId', event.target.value);
                    else next.delete('employeeId');
                    setParams(next);
                  }}
                />
              </div>
              {selected ? (
                <EmployeeAssignments
                  key={selected.id}
                  employeeId={selected.id}
                  options={options}
                  optionsSettled={employeeOptions.isSuccess && employeeOptions.fetchStatus === 'idle'}
                  startsOn={startsOn ?? options.today}
                  onDateChange={setStartsOn}
                />
              ) : (
                <p className="ui-state" role="status">
                  {t('assignmentHistory.selectEmployee')}
                </p>
              )}
            </div>
          );
        }}
      </QueryView>
    </div>
  );
}

function EmployeeAssignments({
  employeeId,
  options,
  optionsSettled,
  startsOn,
  onDateChange,
}: {
  employeeId: number;
  options: AssignmentOptions;
  optionsSettled: boolean;
  startsOn: string;
  onDateChange: (date: string) => void;
}) {
  const [savedId, setSavedId] = useState<number>();
  const employee = options.employees?.find((row) => row.id === employeeId);
  return (
    <>
      {employee && (
        <AssignmentForm
          employee={employee}
          options={options}
          optionsSettled={optionsSettled}
          startsOn={startsOn}
          onDateChange={onDateChange}
          onSaved={(saved) => setSavedId(saved.assignmentId)}
        />
      )}
      <HistoryRows employeeId={employeeId} savedId={savedId} />
    </>
  );
}

function HistoryRows({ employeeId, savedId }: { employeeId: number; savedId?: number }) {
  const { t, i18n } = useTranslation('hr');
  const { t: shared } = useTranslation('shared');
  const format = useFormat();
  const history = useAssignmentHistory(employeeId);
  const columns: Column<AssignmentHistoryRow>[] = [
    { key: 'assignmentId', header: t('assignmentHistory.id'), cell: (row) => String(row.assignmentId) },
    {
      key: 'department',
      header: t('assignmentHistory.department'),
      cell: (row) => assignmentLabel('department', row.departmentCode, row.department, i18n.language),
    },
    {
      key: 'position',
      header: t('assignmentHistory.position'),
      cell: (row) => assignmentLabel('position', row.positionCode, row.position, i18n.language),
    },
    {
      key: 'supervisor',
      header: t('assignmentHistory.supervisor'),
      cell: (row) => row.supervisor?.trim() || t('assignmentHistory.notRecorded'),
    },
    { key: 'startsOn', header: t('assignmentHistory.startsOn'), cell: (row) => format.date(row.startsOn) },
    {
      key: 'endsOn',
      header: t('assignmentHistory.endsOn'),
      cell: (row) => (row.endsOn ? format.date(row.endsOn) : t('assignmentHistory.ongoing')),
    },
  ];

  return (
    <div className="ui-stack">
      <div>
        <Button onClick={() => void history.refetch()} busy={history.isFetching}>
          {shared('actions.refresh')}
        </Button>
      </div>
      <QueryView query={history} isEmpty={(rows) => rows.length === 0} empty={t('assignmentHistory.empty')}>
        {(rows) => (
          <>
            {savedId !== undefined && rows.some((row) => row.assignmentId === savedId) && (
              <p className="ui-state" role="status">
                {t('assignmentHistory.confirmed', { id: savedId })}
              </p>
            )}
            <DataTable
              caption={t('assignmentHistory.title')}
              columns={columns}
              rows={rows}
              rowKey={(row) => row.assignmentId}
            />
          </>
        )}
      </QueryView>
    </div>
  );
}
