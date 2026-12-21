import { useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import { currentLanguage, type Language } from './i18n';

function locale(language: Language): string {
  return language === 'tr' ? 'tr-TR' : 'en-US';
}

/**
 * How numbers, money and dates are shown in each language. Show the amounts the API returns; don't calculate totals
 * in the browser (docs/frontend-guide.md, section 6).
 */
export function formatters(language: Language) {
  const tag = locale(language);
  const quantity = new Intl.NumberFormat(tag, { maximumFractionDigits: 3 });
  const date = new Intl.DateTimeFormat(tag, { dateStyle: 'medium', timeZone: 'UTC' });
  const dateTime = new Intl.DateTimeFormat(tag, { dateStyle: 'medium', timeStyle: 'short' });
  const input = new Intl.NumberFormat(tag, { maximumFractionDigits: 3, useGrouping: false });
  const exact = new Intl.NumberFormat(tag, { maximumFractionDigits: 10 });

  return {
    /** 1.234,50 ₺ or ₺1,234.50. Empty for null. */
    money(value: number | null | undefined, currency = 'TRY'): string {
      return value == null
        ? ''
        : new Intl.NumberFormat(tag, { style: 'currency', currency, currencyDisplay: 'narrowSymbol' }).format(value);
    },
    /** Up to 3 decimals, as quantities are stored; with the unit's label when given. */
    quantity(value: number | null | undefined, unit?: string): string {
      if (value == null) return '';
      return unit ? `${quantity.format(value)} ${unit}` : quantity.format(value);
    },
    /** A day from the API (YYYY-MM-DD), the same day in every time zone. */
    date(value: string | null | undefined): string {
      if (!value) return '';
      const [year, month, day] = value.split('-').map(Number);
      return date.format(new Date(Date.UTC(year!, month! - 1, day!)));
    },
    /** A moment from the API, in the browser's time zone. */
    dateTime(value: string | null | undefined): string {
      return value ? dateTime.format(new Date(value)) : '';
    },
    /** A number as it goes into an input: no grouping, the language's decimal separator. */
    numberInput(value: number | null | undefined): string {
      return value == null ? '' : input.format(value);
    },
    /**
     * Every decimal of a number, with a narrow space between thousands instead of the language's separator: "1 125"
     * or "1,125" in Turkish. Shows a typed number as it will be saved, which "1.125" alone can't in both languages.
     */
    exact(value: number): string {
      return exact
        .formatToParts(value)
        .map((part) => (part.type === 'group' ? '\u202f' : part.value))
        .join('');
    },
  };
}

export type Formatters = ReturnType<typeof formatters>;

/** The formatters for the current language. */
export function useFormat(): Formatters {
  const { i18n } = useTranslation();
  const language: Language = i18n.language === 'tr' ? 'tr' : 'en';
  return useMemo(() => formatters(language), [language]);
}

/**
 * Reads a number typed in the user's language. With both separators, the last one is the decimal separator and the
 * other groups thousands ("1.234,5", "1,234.5"). With one, the language decides: a separator that groups thousands in
 * that language, followed by groups of three digits, groups them ("1,000" in English and "1.000" in Turkish are a
 * thousand); otherwise it's the decimal separator, so "12,5" and "12.5" are both twelve and a half in either language.
 * Returns null for an empty field and NaN for anything else that isn't a number.
 */
export function parseDecimal(text: string, language: Language = currentLanguage()): number | null {
  const compact = text.replace(/\s/g, '');
  if (compact === '') return null;
  const grouping = language === 'tr' ? '.' : ',';
  const groupedThousands = new RegExp(`^-?[1-9]\\d{0,2}(\\${grouping}\\d{3})+$`);
  if (groupedThousands.test(compact)) return Number(compact.split(grouping).join(''));
  const decimal = Math.max(compact.lastIndexOf(','), compact.lastIndexOf('.'));
  const whole = decimal < 0 ? compact : compact.slice(0, decimal);
  const fraction = decimal < 0 ? '' : compact.slice(decimal + 1);
  const hasBoth = compact.includes(',') && compact.includes('.');
  const digits = hasBoth ? whole.replace(/[.,]/g, '') : whole;
  if (!/^-?\d*$/.test(digits) || !/^\d*$/.test(fraction) || (digits === '' && fraction === '') || digits === '-') {
    return Number.NaN;
  }
  return Number(`${digits || '0'}.${fraction || '0'}`);
}

/**
 * A number typed in one language, written as it would be typed in another, with the same value and every decimal:
 * "1.125" in English (one and an eighth) is "1,125" in Turkish. Returns the text unchanged when it isn't a number.
 */
export function retypeDecimal(text: string, from: Language, to: Language): string {
  const value = parseDecimal(text, from);
  if (value === null || Number.isNaN(value) || from === to) return text;
  const plain = String(value);
  return to === 'tr' ? plain.replace('.', ',') : plain;
}
