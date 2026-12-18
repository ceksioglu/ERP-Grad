/** The account roles: one per cycle, plus Admin (src/Erp.Shared/Users/ErpRoles.cs). */
export const Roles = {
  Admin: 'Admin',
  Sales: 'Sales',
  Purchasing: 'Purchasing',
  Production: 'Production',
  HR: 'HR',
} as const;

export type Role = (typeof Roles)[keyof typeof Roles];

/**
 * Which roles each write policy lets in, as in src/Erp.Shared/Users/ErpPolicies.cs (a test keeps the two equal).
 * Anyone signed in can read everything; the API checks every write again.
 */
export const Policies = {
  Admin: [Roles.Admin],
  'Write.Sales': [Roles.Sales, Roles.Admin],
  'Write.Purchasing': [Roles.Purchasing, Roles.Admin],
  'Write.Manufacturing': [Roles.Production, Roles.Admin],
  'Write.HR': [Roles.HR, Roles.Admin],
  'Write.Inventory': [Roles.Production, Roles.Purchasing, Roles.Admin],
  'Read.Salaries': [Roles.HR, Roles.Admin],
} as const satisfies Record<string, readonly Role[]>;

export type Policy = keyof typeof Policies;

/** Whether an account with these roles passes the policy. */
export function allows(roles: readonly string[], policy: Policy): boolean {
  const allowed: readonly string[] = Policies[policy];
  return roles.some((role) => allowed.includes(role));
}
