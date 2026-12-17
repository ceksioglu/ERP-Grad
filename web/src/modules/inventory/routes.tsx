import type { ModuleManifest } from '@/shared/modules';
import { Roles } from '@/shared/roles';
import en from './locales/en.json';
import tr from './locales/tr.json';

/**
 * Stock: ceksioglu. Warehouse work is done by Production and Purchasing.
 *
 * Add each page to routes and its link to menu. Pages go in pages/, one folder per screen with its tests, and every
 * text goes into both locales. docs/frontend-guide.md has the rules; modules/manufacturing has an example to copy.
 */
const inventory: ModuleManifest = {
  id: 'inventory',
  basePath: '/inventory',
  title: 'title',
  menuRoles: [Roles.Production, Roles.Purchasing, Roles.Admin],
  menu: [],
  routes: [],
  texts: { en, tr },
};

export default inventory;
