import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, DataTable, QueryView, SearchField, Section, type Column } from '@/shared/ui';
import { useAllUsers, useEmployeeSearch } from './queries';
import type { Employee, User } from './values';

/**
 * Chooses the employee a new account belongs to: active employees by number or name. One that already has an account
 * shows it instead of Choose, since an employee has at most one.
 */
export function EmployeePicker({
  chosen,
  onChoose,
  disabled,
  error,
}: {
  chosen: Employee | null;
  onChoose: (employee: Employee | null) => void;
  disabled?: boolean;
  error?: string;
}) {
  const { t } = useTranslation();
  const [search, setSearch] = useState('');
  const employees = useEmployeeSearch(search);
  const accounts = useAllUsers();
  const accountOf = new Map<number, User>((accounts.data?.items ?? []).map((user) => [user.employeeId, user]));

  if (chosen) {
    return (
      <Section
        title={t('admin:users.fields.employee')}
        actions={
          <Button disabled={disabled} onClick={() => onChoose(null)}>
            {t('admin:users.picker.change')}
          </Button>
        }
      >
        <p>
          <strong>
            {chosen.employeeNo} · {chosen.firstName} {chosen.lastName}
          </strong>
        </p>
      </Section>
    );
  }

  const columns: Column<Employee>[] = [
    { key: 'number', header: t('admin:users.picker.number'), nowrap: true, cell: (row) => row.employeeNo },
    { key: 'name', header: t('admin:users.picker.name'), cell: (row) => `${row.firstName} ${row.lastName}` },
    {
      key: 'choose',
      header: <span className="visually-hidden">{t('admin:users.picker.choose')}</span>,
      align: 'end',
      cell: (row) => {
        const account = accountOf.get(row.employeeId);
        if (account) {
          return (
            <span>
              {t('admin:users.picker.hasAccount')} <Link to={`../${account.userId}`}>{account.userName}</Link>
            </span>
          );
        }
        return (
          <Button
            disabled={disabled || accounts.isPending}
            onClick={() => onChoose(row)}
            aria-label={t('admin:users.picker.chooseOne', { number: row.employeeNo })}
          >
            {t('admin:users.picker.choose')}
          </Button>
        );
      },
    },
  ];

  return (
    <Section title={t('admin:users.fields.employee')} description={t('admin:users.picker.description')}>
      <div className="ui-filters">
        <SearchField
          label={t('admin:users.picker.search')}
          value={search}
          onSearch={setSearch}
          maxLength={150}
          disabled={disabled}
        />
      </div>
      {error && (
        <p className="ui-field__error" role="alert">
          {error}
        </p>
      )}
      <QueryView
        query={employees}
        isEmpty={(page) => page.total === 0}
        empty={search ? t('admin:users.picker.noMatch') : t('admin:users.picker.none')}
      >
        {(page) => (
          <>
            <DataTable
              caption={t('admin:users.picker.caption')}
              columns={columns}
              rows={page.items}
              rowKey={(row) => row.employeeId}
            />
            {page.total > page.items.length && (
              <p className="ui-field__hint">
                {t('admin:users.picker.more', { shown: page.items.length, total: page.total })}
              </p>
            )}
          </>
        )}
      </QueryView>
    </Section>
  );
}
