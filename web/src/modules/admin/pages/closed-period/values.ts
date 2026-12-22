import type { TFunction } from 'i18next';
import type { components } from '@/shared/api/generated/schema';
import type { Formatters } from '@/shared/format';

export type ClosedPeriod = components['schemas']['ClosedPeriodDetails'];
export type ClosedPeriodMove = components['schemas']['ClosedPeriodMove'];
export type ClosedPeriodRequest = components['schemas']['ClosedPeriodRequest'];

/** Today in the browser's time zone, written as the API writes a day (YYYY-MM-DD), so two days compare as text. */
export function today(now = new Date()): string {
  const month = String(now.getMonth() + 1).padStart(2, '0');
  return `${now.getFullYear()}-${month}-${String(now.getDate()).padStart(2, '0')}`;
}

/** The day before or after another. */
export function addDays(day: string, days: number): string {
  const [year, month, date] = day.split('-').map(Number);
  return new Date(Date.UTC(year!, month! - 1, date! + days)).toISOString().slice(0, 10);
}

/**
 * What's wrong with the last day to close, or undefined. The API checks it again: it takes only days before today, and
 * the date only moves forward (CORE-7).
 */
export function dayError(
  day: string,
  closedThrough: string | null | undefined,
  t: TFunction,
  format: Formatters,
): string | undefined {
  if (!day) return t('shared:fields.required');
  if (day >= today()) return t('admin:closedPeriod.errors.notPast');
  if (closedThrough && day <= closedThrough) {
    return t('admin:closedPeriod.errors.alreadyClosed', { date: format.date(closedThrough) });
  }
  return undefined;
}
