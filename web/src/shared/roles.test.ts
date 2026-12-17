import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { describe, expect, it } from 'vitest';
import { allows, Policies, Roles } from './roles';

/** The policies as the API has them, read from src/Erp.Shared/Users/ErpPolicies.cs. */
function apiPolicies(): Record<string, string[]> {
  const source = readFileSync(resolve(process.cwd(), '../src/Erp.Shared/Users/ErpPolicies.cs'), 'utf8');
  const names = Object.fromEntries(
    [...source.matchAll(/public const string (\w+) = "([^"]+)";/g)].map(([, constant, name]) => [constant, name]),
  );
  return Object.fromEntries(
    [...source.matchAll(/\[(\w+)\] = \[([^\]]*)\]/g)].map(([, constant, roles]) => [
      names[constant!]!,
      [...roles!.matchAll(/ErpRoles\.(\w+)/g)].map(([, role]) => Roles[role as keyof typeof Roles]),
    ]),
  );
}

describe('roles', () => {
  it('match the API policies, so a hidden button is exactly one the API would refuse', () => {
    expect(Policies).toEqual(apiPolicies());
  });

  it('let Admin through every policy', () => {
    for (const policy of Object.keys(Policies) as (keyof typeof Policies)[]) {
      expect(allows([Roles.Admin], policy)).toBe(true);
    }
  });

  it('keep the other cycles read-only', () => {
    expect(allows([Roles.Sales], 'Write.Manufacturing')).toBe(false);
    expect(allows([Roles.Production], 'Write.Manufacturing')).toBe(true);
    expect(allows([Roles.Purchasing], 'Write.Inventory')).toBe(true);
  });
});
