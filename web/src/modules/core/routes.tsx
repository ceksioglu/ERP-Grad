import type { ModuleManifest } from '@/shared/modules';
import { Roles } from '@/shared/roles';
import en from './locales/en.json';
import tr from './locales/tr.json';

/**
 * Master data: ceksioglu. User accounts are in modules/admin.
 *
 * Add each page to routes and its link to menu. Pages go in pages/, one folder per screen with its tests, and every
 * text goes into both locales. docs/frontend-guide.md has the rules; modules/manufacturing has an example to copy.
 */
const core: ModuleManifest = {
  id: 'core',
  basePath: '/master-data',
  title: 'title',
  menuRoles: [Roles.Admin],
  menu: [],
  routes: [],
  texts: { en, tr },
};

export default core;
