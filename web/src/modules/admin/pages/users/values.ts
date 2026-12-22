import type { TFunction } from 'i18next';
import type { components } from '@/shared/api/generated/schema';
import type { Formatters } from '@/shared/format';
import { Roles, type Role } from '@/shared/roles';
import type { BadgeTone } from '@/shared/ui';

export type User = components['schemas']['UserDetails'];
export type NewUser = components['schemas']['NewUser'];
export type Employee = components['schemas']['EmployeeView'];

/** Every role, in the order the API lists an account's roles (ErpRoles.All). */
export const allRoles: readonly Role[] = [Roles.Admin, Roles.Sales, Roles.Purchasing, Roles.Production, Roles.HR];

/**
 * What the account's state badges say. Whether it can sign in comes first: never "Open" for an employee who isn't
 * active, who can't sign in whatever the lock says (CORE-2). The employee and the lock follow, each with its own badge.
 */
export function statusBadges(user: User, t: TFunction, format: Formatters): { label: string; tone: BadgeTone }[] {
  const badges: { label: string; tone: BadgeTone }[] = [];
  if (!user.employeeActive)
    badges.push(
      { label: t('admin:users.status.cannotSignIn'), tone: 'danger' },
      { label: t('admin:users.status.employeeInactive'), tone: 'neutral' },
    );
  else if (!user.locked) badges.push({ label: t('admin:users.status.open'), tone: 'success' });
  if (user.locked && user.lockedUntil)
    badges.push({
      label: t('admin:users.status.lockedUntil', { time: format.dateTime(user.lockedUntil) }),
      tone: 'warning',
    });
  else if (user.locked) badges.push({ label: t('admin:users.status.locked'), tone: 'danger' });
  return badges;
}

/** The roles as a list for reading: "Admin, Sales", or a note when there are none. */
export function roleList(roles: readonly string[], t: TFunction): string {
  return roles.length > 0 ? roles.join(', ') : t('admin:users.noRoles');
}

/**
 * Why the API would refuse this username, or null: Identity's default characters (English letters, digits and
 * - . _ @ +), at most 256 of them.
 */
export function userNameError(userName: string, t: TFunction): string | null {
  if (userName === '') return t('shared:fields.required');
  if (!/^[A-Za-z0-9\-._@+]+$/.test(userName)) return t('admin:users.errors.userName');
  if (userName.length > 256) return t('admin:users.errors.userNameLength');
  return null;
}

/**
 * Why the API would refuse this password, or null: at least 8 characters, with an upper-case letter, a lower-case
 * letter and a digit (src/Erp.Core/Accounts/AccountServices.cs). Identity counts any letter with a case, so Ş and ğ
 * count too; a digit is 0–9.
 */
export function passwordError(password: string, t: TFunction): string | null {
  if (password === '') return t('shared:fields.required');
  const strong = password.length >= 8 && /\p{Lu}/u.test(password) && /\p{Ll}/u.test(password) && /[0-9]/.test(password);
  return strong ? null : t('admin:users.errors.password');
}

/** A username to start from: "Ayşe Nur Demir" gives "ayse.nur.demir". The Admin can change it. */
export function suggestedUserName(employee: Pick<Employee, 'firstName' | 'lastName'>): string {
  const turkish: Record<string, string> = { ç: 'c', ğ: 'g', ı: 'i', ö: 'o', ş: 's', ü: 'u' };
  return `${employee.firstName} ${employee.lastName}`
    .toLocaleLowerCase('tr-TR')
    .replace(/[çğıöşü]/g, (letter) => turkish[letter]!)
    .normalize('NFD')
    .replace(/[^a-z0-9\s.-]/g, '')
    .trim()
    .split(/\s+/)
    .join('.');
}
