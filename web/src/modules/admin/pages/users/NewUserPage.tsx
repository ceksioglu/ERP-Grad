import { useQueryClient } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Navigate, useNavigate } from 'react-router';
import { api } from '@/shared/api/client';
import { useCan } from '@/shared/api/session';
import type { Role } from '@/shared/roles';
import { Button, Message, PageHeader, PasswordField, ProblemMessage, TextField } from '@/shared/ui';
import { EmployeePicker } from './EmployeePicker';
import { usePasswordWrite } from './password-write';
import { userKeys } from './queries';
import { RoleChoices } from './RoleChoices';
import { passwordError, suggestedUserName, userNameError, type Employee, type User } from './values';

type Errors = Partial<Record<'employee' | 'userName' | 'password' | 'repeat', string>>;

/**
 * A new account for an employee. It carries a password, so it isn't kept for a Retry: without a clear answer the
 * Admin looks for it in the list before trying again (the API refuses a second account for the same employee).
 */
export function NewUserPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const canWrite = useCan('Admin');
  const write = usePasswordWrite<User>();
  const [employee, setEmployee] = useState<Employee | null>(null);
  const [userName, setUserName] = useState('');
  const [suggested, setSuggested] = useState('');
  const [password, setPassword] = useState('');
  const [repeat, setRepeat] = useState('');
  const [roles, setRoles] = useState<Role[]>([]);
  const [errors, setErrors] = useState<Errors>({});

  if (!canWrite) return <Navigate to=".." replace />;

  // A suggestion follows the chosen employee until the Admin types a username of their own.
  function choose(next: Employee | null) {
    setEmployee(next);
    if (!next || (userName !== '' && userName !== suggested)) return;
    setSuggested(suggestedUserName(next));
    setUserName(suggestedUserName(next));
  }

  async function submit(event: FormEvent) {
    event.preventDefault();
    const found: Errors = {};
    if (!employee) found.employee = t('admin:users.errors.employee');
    const nameProblem = userNameError(userName.trim(), t);
    if (nameProblem) found.userName = nameProblem;
    const passwordProblem = passwordError(password, t);
    if (passwordProblem) found.password = passwordProblem;
    else if (repeat !== password) found.repeat = t('admin:users.errors.mismatch');
    setErrors(found);
    if (Object.keys(found).length > 0 || !employee) return;

    const created = await write.send((signal) =>
      api.POST('/api/users', {
        body: { userName: userName.trim(), employeeId: employee.employeeId, password, roles },
        signal,
      }),
    );
    if (created?.data) {
      await queryClient.invalidateQueries({ queryKey: userKeys.all });
      void navigate(`../${created.data.userId}`, { replace: true });
    }
  }

  const api400 = write.fieldErrors;
  const busy = write.busy;
  return (
    <div className="ui-stack">
      <PageHeader title={t('admin:users.newTitle')} back=".." />
      <EmployeePicker chosen={employee} onChoose={choose} disabled={busy} error={errors.employee} />
      <form className="ui-card ui-stack" onSubmit={(event) => void submit(event)} noValidate>
        <fieldset disabled={busy} className="ui-form">
          <TextField
            label={t('admin:users.fields.userName')}
            hint={t('admin:users.fields.userNameHint')}
            value={userName}
            onChange={(event) => setUserName(event.target.value)}
            maxLength={256}
            autoComplete="off"
            error={errors.userName ?? api400.userName}
          />
          <PasswordField
            label={t('admin:users.fields.password')}
            hint={t('admin:users.fields.passwordHint')}
            value={password}
            onChange={(event) => setPassword(event.target.value)}
            autoComplete="new-password"
            error={errors.password ?? api400.password}
          />
          <PasswordField
            label={t('admin:users.fields.repeat')}
            value={repeat}
            onChange={(event) => setRepeat(event.target.value)}
            autoComplete="new-password"
            error={errors.repeat}
          />
          <RoleChoices roles={roles} onChange={setRoles} hint={t('admin:users.fields.rolesHint')} />
        </fieldset>
        {write.status === 'noAnswer' && <Message tone="warning">{t('admin:users.createNoAnswer')}</Message>}
        {write.status === 'refused' && write.problem && <ProblemMessage problem={write.problem} />}
        <div className="ui-row">
          <Button type="submit" variant="primary" busy={busy}>
            {t('admin:users.create')}
          </Button>
        </div>
      </form>
    </div>
  );
}
