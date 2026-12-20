import { useTranslation } from 'react-i18next';
import type { Role } from '@/shared/roles';
import { CheckboxField, CheckboxGroup } from '@/shared/ui';
import { allRoles } from './values';

/** A checkbox per role, each with what it lets the account do. `keepAdmin`: the Admin box stays ticked (own account). */
export function RoleChoices({
  roles,
  onChange,
  keepAdmin = false,
  hint,
}: {
  roles: readonly Role[];
  onChange: (roles: Role[]) => void;
  keepAdmin?: boolean;
  hint?: string;
}) {
  const { t } = useTranslation();
  const toggle = (role: Role, on: boolean) =>
    onChange(allRoles.filter((each) => (each === role ? on : roles.includes(each))));
  return (
    <CheckboxGroup label={t('admin:users.fields.roles')} hint={hint}>
      {allRoles.map((role) => (
        <CheckboxField
          key={role}
          label={t(`admin:users.roles.${role}`)}
          checked={roles.includes(role)}
          disabled={keepAdmin && role === 'Admin'}
          onChange={(event) => toggle(role, event.target.checked)}
        />
      ))}
    </CheckboxGroup>
  );
}
