import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render } from '@testing-library/react';
import type { ReactNode } from 'react';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { vi } from 'vitest';
import { routes } from '@/app/routes';
import { SessionContext, type SessionUser, type SessionValue } from '@/shared/api/session';
import { sessionStore } from '@/shared/api/session-store';
import type { Role } from '@/shared/roles';

export function testUser(roles: Role[], userId = 7): SessionUser {
  return {
    userId,
    userName: `user${userId}`,
    employeeId: userId,
    employeeNo: `E-${String(userId).padStart(4, '0')}`,
    employeeName: `Test User ${userId}`,
    employeeActive: true,
    roles,
    locked: false,
    lockedUntil: null,
  };
}

/** Signed in as this user, with a token the fake API gets in its Authorization header. */
export function signedIn(user: SessionUser): SessionValue {
  sessionStore.save({ accessToken: 'test-token', expiresAt: new Date(Date.now() + 3_600_000).toISOString() });
  return {
    status: 'signedIn',
    user,
    reason: null,
    signIn: vi.fn(async () => null),
    signOut: vi.fn(),
    recheck: vi.fn(),
  };
}

export function testQueryClient(): QueryClient {
  return new QueryClient({ defaultOptions: { queries: { retry: false } } });
}

/** Providers for hooks and single components: a fresh cache and a signed-in user. */
export function providers(session: SessionValue, queryClient = testQueryClient()) {
  return function Providers({ children }: { children: ReactNode }) {
    return (
      <QueryClientProvider client={queryClient}>
        <SessionContext.Provider value={session}>{children}</SessionContext.Provider>
      </QueryClientProvider>
    );
  };
}

/** The whole app at an address, signed in with these roles. */
export function renderApp(path: string, roles: Role[]) {
  const session = signedIn(testUser(roles));
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  const Providers = providers(session);
  const view = render(
    <Providers>
      <RouterProvider router={router} />
    </Providers>,
  );
  return { ...view, router, session };
}
