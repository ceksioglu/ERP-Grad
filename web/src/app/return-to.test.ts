import { describe, expect, it } from 'vitest';
import { safeReturn } from './return-to';

describe('safeReturn', () => {
  it.each([
    ['/manufacturing/plans/4', '/manufacturing/plans/4'],
    ['/manufacturing/orders?status=PLANNED&page=2', '/manufacturing/orders?status=PLANNED&page=2'],
    ['/sales-orders#lines', '/sales-orders#lines'],
  ])('goes back to %j inside the app', (value, path) => {
    expect(safeReturn(value)).toBe(path);
  });

  it.each([
    null,
    '',
    'https://evil.example/login',
    '//evil.example/login',
    '/\\evil.example/login',
    '/\\/evil.example',
    '/\t/evil.example',
    '/\n/evil.example',
    'javascript:alert(1)',
    '/sign-in',
    '/sign-in?returnTo=%2F',
  ])('goes to the start page instead of %j', (value) => {
    expect(safeReturn(value)).toBe('/');
  });
});
