import type { ModuleManifest } from '@/shared/modules';
import { Roles } from '@/shared/roles';
import en from './locales/en.json';
import tr from './locales/tr.json';
import { ItemPage } from './pages/items/ItemPage';
import { ItemsPage } from './pages/items/ItemsPage';
import { NewItemPage } from './pages/items/NewItemPage';

/**
 * Master data and user accounts: ceksioglu.
 *
 * Add each page to routes and its link to menu. Pages go in pages/, one folder per screen with its tests, and every
 * text goes into both locales. docs/frontend-guide.md has the rules; modules/manufacturing has an example to copy.
 *
 * Each menu entry is shown to whoever can change what it lists; everyone signed in can still open the pages and read.
 */
const core: ModuleManifest = {
  id: 'core',
  basePath: '/master-data',
  title: 'title',
  menuRoles: [Roles.Admin],
  menu: [{ path: 'items', label: 'items.title' }],
  // Nested, so ".." in a page goes back to the list.
  routes: [
    {
      path: 'items',
      children: [
        { index: true, element: <ItemsPage /> },
        { path: 'new', element: <NewItemPage /> },
        { path: ':id', element: <ItemPage /> },
      ],
    },
  ],
  texts: { en, tr },
};

export default core;
