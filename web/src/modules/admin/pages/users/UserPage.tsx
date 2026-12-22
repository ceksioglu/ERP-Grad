import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { api } from '@/shared/api/client';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useSession } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { Roles, type Role } from '@/shared/roles';
import {
  Button,
  ConfirmButton,
  Dialog,
  Message,
  PageHeader,
  PasswordField,
  ProblemMessage,
  QueryView,
  SaveBar,
  Section,
  StatusBadge,
} from '@/shared/ui';
import { usePasswordWrite } from './password-write';
import { userKeys, useUser } from './queries';
import { RoleChoices } from './RoleChoices';
import { allRoles, passwordError, roleList, statusBadges, type User } from './values';

/** One account: its state, its roles, a new password, and locking it or unlocking it. */
export function UserPage() {
  const id = Number(useParams().id);
  const user = useUser(id);
  return <QueryView query={user}>{(details) => <UserDetails key={details.userId} details={details} />}</QueryView>;
}

function UserDetails({ details }: { details: User }) {
  const { t } = useTranslation();
  const format = useFormat();
  const session = useSession();
  const own = session.user?.userId === details.userId;
  const id = details.userId;
  const lock = useSave({ id: `admin.user.${id}.lock`, refresh: [userKeys.all] });

  // Only Admins read accounts (the API answers 403 to anyone else), so everyone here may change them.
  const actions = details.locked ? (
    <ConfirmButton
      variant="primary"
      confirmVariant="primary"
      disabled={lock.locked}
      busy={lock.status === 'saving'}
      title={t('admin:users.unlockTitle', { userName: details.userName })}
      message={
        <>
          {details.employeeActive
            ? t('admin:users.unlockMessage', { roles: roleList(details.roles, t) })
            : t('admin:users.unlockInactive', {
                employee: details.employeeNo,
                roles: roleList(details.roles, t),
              })}{' '}
          {details.roles.length > 0 && t('admin:users.unlockCheck')}
        </>
      }
      onConfirm={() => void lock.save(saveRequest('post', '/api/users/{id}/unlock', { params: { path: { id } } }))}
    >
      {t('admin:users.unlock')}
    </ConfirmButton>
  ) : (
    !own && (
      <ConfirmButton
        variant="danger"
        disabled={lock.locked}
        busy={lock.status === 'saving'}
        title={t('admin:users.lockTitle', { userName: details.userName })}
        message={t('admin:users.lockMessage')}
        onConfirm={() => void lock.save(saveRequest('post', '/api/users/{id}/lock', { params: { path: { id } } }))}
      >
        {t('admin:users.lock')}
      </ConfirmButton>
    )
  );

  return (
    <div className="ui-stack">
      <PageHeader
        title={details.userName}
        description={
          <>
            {details.employeeNo} · {details.employeeName}{' '}
            {statusBadges(details, t, format).map((badge) => (
              <StatusBadge key={badge.label} label={badge.label} tone={badge.tone} />
            ))}
          </>
        }
        back=".."
        actions={actions}
      />
      {lock.status !== 'idle' && <SaveBar save={lock} />}
      {details.locked && details.lockedUntil && (
        <Message tone="info">
          {t(details.employeeActive ? 'admin:users.lockedByPasswords' : 'admin:users.lockedByPasswordsInactive', {
            time: format.dateTime(details.lockedUntil),
          })}
        </Message>
      )}
      {!details.employeeActive && (
        <Message tone="warning">{t('admin:users.employeeInactive', { employee: details.employeeNo })}</Message>
      )}
      <RolesSection details={details} own={own} />
      <PasswordSection details={details} own={own} />
    </div>
  );
}

/**
 * The account's roles. A change ends the account's sign-ins, so after changing their own the Admin signs in again;
 * their own Admin box stays ticked (the API refuses taking it away).
 */
function RolesSection({ details, own }: { details: User; own: boolean }) {
  const { t } = useTranslation();
  const session = useSession();
  const id = details.userId;
  const saved = details.roles.filter((role): role is Role => (allRoles as readonly string[]).includes(role));
  const save = useSave({
    id: `admin.user.${id}.roles`,
    refresh: [userKeys.all],
    onSaved: (answer: User) => {
      if (own && !sameRoles(answer.roles, saved)) session.signOut('rolesChanged');
    },
  });
  const pending = (save.pending?.body as { roles?: Role[] } | undefined)?.roles;
  const [roles, setRoles] = useState<Role[]>(pending ?? saved);
  const changed = !sameRoles(roles, saved);

  function submit(event: FormEvent) {
    event.preventDefault();
    void save.save(saveRequest('put', '/api/users/{id}/roles', { params: { path: { id } }, body: { roles } }));
  }

  return (
    <Section title={t('admin:users.fields.roles')} description={t('admin:users.rolesDescription')}>
      <form className="ui-stack" onSubmit={submit} noValidate>
        <fieldset disabled={save.locked} className="ui-form">
          <RoleChoices
            roles={roles}
            onChange={(next) => {
              setRoles(next);
              save.reset();
            }}
            keepAdmin={own && saved.includes(Roles.Admin)}
            hint={own ? t('admin:users.ownRolesHint') : t('admin:users.fields.rolesHint')}
          />
        </fieldset>
        <SaveBar save={save}>
          <Button type="submit" variant="primary" disabled={save.locked || !changed}>
            {t('admin:users.saveRoles')}
          </Button>
        </SaveBar>
      </form>
    </Section>
  );
}

function sameRoles(a: readonly string[], b: readonly string[]): boolean {
  return a.length === b.length && a.every((role) => b.includes(role));
}

/** A new password for someone else's account; their own goes through Change password, which asks for the current one. */
function PasswordSection({ details, own }: { details: User; own: boolean }) {
  const { t } = useTranslation();
  const write = usePasswordWrite<unknown>();
  const [open, setOpen] = useState(false);
  const [password, setPassword] = useState('');
  const [repeat, setRepeat] = useState('');
  const [errors, setErrors] = useState<{ password?: string; repeat?: string }>({});

  if (own) {
    return (
      <Section title={t('admin:users.password')}>
        <p>
          {t('admin:users.ownPassword')} <Link to="/account/password">{t('admin:users.changeOwnPassword')}</Link>
        </p>
      </Section>
    );
  }

  function close() {
    if (write.busy) return;
    setOpen(false);
    setPassword('');
    setRepeat('');
    setErrors({});
    write.reset();
  }

  async function submit(event: FormEvent) {
    event.preventDefault();
    const found: { password?: string; repeat?: string } = {};
    const problem = passwordError(password, t);
    if (problem) found.password = problem;
    else if (repeat !== password) found.repeat = t('admin:users.errors.mismatch');
    setErrors(found);
    if (Object.keys(found).length > 0) return;
    const saved = await write.send((signal) =>
      api.POST('/api/users/{id}/reset-password', {
        params: { path: { id: details.userId } },
        body: { newPassword: password },
        signal,
      }),
    );
    if (saved) {
      // The message stays on the page; the password goes from the browser's memory.
      setOpen(false);
      setPassword('');
      setRepeat('');
    }
  }

  const done = write.status === 'done';
  const formId = `admin-user-${details.userId}-password`;
  return (
    <Section
      title={t('admin:users.password')}
      description={t('admin:users.passwordDescription')}
      actions={
        <Button
          onClick={() => {
            write.reset();
            setOpen(true);
          }}
        >
          {t('admin:users.resetPassword')}
        </Button>
      }
    >
      {done && <Message tone="success">{t('admin:users.passwordReset', { userName: details.userName })}</Message>}
      {open && (
        <Dialog
          title={t('admin:users.resetTitle', { userName: details.userName })}
          onClose={close}
          actions={
            <>
              <Button onClick={close} disabled={write.busy}>
                {t('shared:actions.cancel')}
              </Button>
              <Button type="submit" form={formId} variant="primary" busy={write.busy}>
                {t('admin:users.resetPassword')}
              </Button>
            </>
          }
        >
          <form id={formId} className="ui-stack" onSubmit={(event) => void submit(event)} noValidate>
            <PasswordField
              label={t('admin:users.fields.newPassword')}
              hint={t('admin:users.fields.passwordHint')}
              value={password}
              onChange={(event) => setPassword(event.target.value)}
              autoComplete="new-password"
              disabled={write.busy}
              error={errors.password ?? write.fieldErrors.newPassword}
            />
            <PasswordField
              label={t('admin:users.fields.repeat')}
              value={repeat}
              onChange={(event) => setRepeat(event.target.value)}
              autoComplete="new-password"
              disabled={write.busy}
              error={errors.repeat}
            />
            {write.status === 'noAnswer' && <Message tone="warning">{t('admin:users.resetNoAnswer')}</Message>}
            {write.status === 'refused' && write.problem && <ProblemMessage problem={write.problem} />}
          </form>
        </Dialog>
      )}
    </Section>
  );
}
