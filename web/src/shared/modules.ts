import type { RouteObject } from 'react-router';
import type { Texts } from './i18n';
import type { Role } from './roles';

/** A link in the menu. */
export interface MenuEntry {
  /** Below the module's basePath: "work-centers". */
  path: string;
  /** A key in the module's texts. */
  label: string;
  /** Who sees this entry; the module's menuRoles by default. */
  roles?: readonly Role[];
}

/**
 * What a module adds to the app: its pages, its menu entries and its texts. Each module exports one from its
 * routes.tsx, and src/app/modules.ts lists them all, so a module's pull request changes only its own folder.
 */
export interface ModuleManifest {
  /** Also the namespace of its texts: t('manufacturing:workCenters.title'). */
  id: string;
  /** Where its pages live: "/manufacturing". */
  basePath: string;
  /** A key in its texts: the menu section's heading. */
  title: string;
  /** Who sees its menu section: its own cycle and Admin. Everyone signed in can still open its pages and read. */
  menuRoles: readonly Role[];
  menu: readonly MenuEntry[];
  /** Below basePath. */
  routes: RouteObject[];
  texts: Texts;
}
