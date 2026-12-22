import type { ModuleManifest } from '@/shared/modules';
import { Roles } from '@/shared/roles';
import en from './locales/en.json';
import tr from './locales/tr.json';
import { ClosedPeriodPage } from './pages/closed-period/ClosedPeriodPage';
import { NewUserPage } from './pages/users/NewUserPage';
import { UserPage } from './pages/users/UserPage';
import { UsersPage } from './pages/users/UsersPage';

/**
 * Administration: user accounts (/api/users, Admin only) and the closed period (/api/closed-period, which everyone can
 * read). ceksioglu.
 *
 * Add each page to routes and its link to menu. Pages go in pages/, one folder per screen with its tests, and every
 * text goes into both locales. docs/frontend-guide.md has the rules.
 */
const admin: ModuleManifest = {
  id: 'admin',
  basePath: '/admin',
  title: 'title',
  menuRoles: [Roles.Admin],
  menu: [
    { path: 'users', label: 'users.title' },
    { path: 'closed-period', label: 'closedPeriod.title' },
  ],
  // Nested, so ".." in a page goes back to the list.
  routes: [
    {
      path: 'users',
      children: [
        { index: true, element: <UsersPage /> },
        { path: 'new', element: <NewUserPage /> },
        { path: ':id', element: <UserPage /> },
      ],
    },
    { path: 'closed-period', element: <ClosedPeriodPage /> },
  ],
  texts: { en, tr },
};

export default admin;
