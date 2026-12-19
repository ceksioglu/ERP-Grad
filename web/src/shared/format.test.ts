import { describe, expect, it } from 'vitest';
import { formatters, parseDecimal } from './format';

describe('parseDecimal', () => {
  it.each([
    ['12,5', 12.5],
    ['12.5', 12.5],
    ['  8 ', 8],
    ['1.234,5', 1234.5],
    ['1,234.5', 1234.5],
    ['0,125', 0.125],
    [',5', 0.5],
    ['-3', -3],
  ])('reads %j as %d', (text, value) => {
    expect(parseDecimal(text)).toBe(value);
  });

  it.each([
    ['1,000', 'en', 1000],
    ['2,500', 'en', 2500],
    ['-12,345,678', 'en', -12345678],
    ['1.000', 'tr', 1000],
    ['12.345.678', 'tr', 12345678],
    ['1.000', 'en', 1],
    ['1,000', 'tr', 1],
    ['2,500', 'tr', 2.5],
    ['12,5', 'en', 12.5],
    ['12.5', 'tr', 12.5],
    ['0,125', 'en', 0.125],
    ['0.125', 'tr', 0.125],
    ['1,000.5', 'en', 1000.5],
    ['1.000,5', 'tr', 1000.5],
  ] as const)(
    'reads %j in %s as %d: a thousands separator only where the language groups with it',
    (text, language, value) => {
      expect(parseDecimal(text, language)).toBe(value);
    },
  );

  it('reads an empty field as null', () => {
    expect(parseDecimal('   ')).toBeNull();
  });

  it.each(['abc', '12a', '1,2,3x', '-', '.', '1e5'])('reads %j as not a number', (text) => {
    expect(parseDecimal(text)).toBeNaN();
  });
});

describe('formatters', () => {
  it('shows money and quantities in each language', () => {
    const en = formatters('en');
    const tr = formatters('tr');

    expect(en.money(1234.5)).toBe('₺1,234.50');
    expect(tr.money(1234.5)).toBe('₺1.234,50');
    expect(en.quantity(2.125, 'kg')).toBe('2.125 kg');
    expect(tr.quantity(2.125)).toBe('2,125');
    expect(en.money(null)).toBe('');
  });

  it('shows an API day as that day in every time zone', () => {
    expect(formatters('en').date('2026-12-01')).toBe('Dec 1, 2026');
    expect(formatters('tr').date('2026-12-01')).toBe('1 Ara 2026');
  });

  it('puts numbers into inputs without grouping, with the language separator', () => {
    expect(formatters('tr').numberInput(1234.5)).toBe('1234,5');
    expect(formatters('en').numberInput(1234.5)).toBe('1234.5');
    expect(formatters('en').numberInput(null)).toBe('');
  });
});
