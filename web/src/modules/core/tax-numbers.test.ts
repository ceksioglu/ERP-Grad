import { describe, expect, it } from 'vitest';
import { isValidTckn, isValidVkn, taxNumberProblem } from './tax-numbers';

// The same numbers as tests/Erp.UnitTests/Foundation/TaxNumberTests.cs, so the browser and the API agree.
describe('tax numbers', () => {
  it.each([
    ['1234567890', true],
    ['0123456789', true],
    ['2345678909', true],
    ['2345678901', false], // last digit off
    ['123456789', false], // too short
    ['12345678901', false], // too long
    ['12345678a0', false],
  ])('VKN %s is %s', (number, valid) => expect(isValidVkn(number)).toBe(valid));

  it.each([
    ['12345678950', true],
    ['10000000146', true],
    ['12345678901', false], // check digits off
    ['02345678950', false], // starts with 0
    ['1234567895', false], // too short
    ['1234567895x', false],
  ])('TC kimlik no %s is %s', (number, valid) => expect(isValidTckn(number)).toBe(valid));

  it('accepts the sample customers and suppliers', () => {
    for (const vkn of [
      '1234567890',
      '2345678909',
      '3456789014',
      '5678901233',
      '6789012346',
      '7890123451',
      '8901234565',
    ])
      expect(isValidVkn(vkn)).toBe(true);
    for (const tckn of ['12345678950', '23456789060']) expect(isValidTckn(tckn)).toBe(true);
  });

  it('says whether the shape or the check digits are wrong', () => {
    expect(taxNumberProblem('1234567890', false)).toBeNull();
    expect(taxNumberProblem('12345678950', true)).toBeNull();
    expect(taxNumberProblem('12345678950', false)).toBe('vknShape');
    expect(taxNumberProblem('1234567890', true)).toBe('tcknShape');
    expect(taxNumberProblem('02345678950', true)).toBe('tcknShape');
    expect(taxNumberProblem('2345678901', false)).toBe('checkDigits');
    expect(taxNumberProblem('12345678901', true)).toBe('checkDigits');
  });
});
