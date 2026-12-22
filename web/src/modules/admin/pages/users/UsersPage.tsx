import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useSession } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { useListParams } from '@/shared/list-params';
import { DataTable, LinkButton, PageHeader, Pager, QueryView, StatusBadge, type Column } from '@/shared/ui';
import { useUsers } from './queries';
import { roleList, statusBadges, type User } from './values';

/** Every account by username: its employee, its roles and whether it can sign in. No filters: a company has few. */
export function UsersPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const session = useSession();
  const list = useListParams({});
  const users = useUsers({ page: list.page, pageSize: list.pageSize });

  const columns: Column<User>[] = [
    {
      key: 'userName',
      header: t('admin:users.fields.userName'),
      nowrap: true,
      cell: (row) => (
        <>
          <Link to={String(row.userId)}>{row.userName}</Link>
          {row.userId === session.user?.userId && ` (${t('admin:users.you')})`}
        </>
      ),
    },
    {
      key: 'employee',
      header: t('admin:users.fields.employee'),
      cell: (row) => `${row.employeeNo} · ${row.employeeName}`,
    },
    { key: 'roles', header: t('admin:users.fields.roles'), cell: (row) => roleList(row.roles, t) },
    {
      key: 'status',
      header: t('admin:users.fields.status'),
      cell: (row) => (
        <span className="ui-row">
          {statusBadges(row, t, format).map((badge) => (
            <StatusBadge key={badge.label} label={badge.label} tone={badge.tone} />
          ))}
        </span>
      ),
    },
  ];

  return (
    <div className="ui-stack">
      <PageHeader
        title={t('admin:users.title')}
        description={t('admin:users.description')}
        actions={
          <LinkButton to="new" variant="primary">
            {t('admin:users.new')}
          </LinkButton>
        }
      />
      <QueryView query={users} isEmpty={(page) => page.total === 0} empty={t('admin:users.empty')}>
        {(page) => (
          <>
            <DataTable
              caption={t('admin:users.title')}
              columns={columns}
              rows={page.items}
              rowKey={(row) => row.userId}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onPage={list.setPage} />
          </>
        )}
      </QueryView>
    </div>
  );
}
