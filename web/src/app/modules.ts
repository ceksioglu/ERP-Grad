import admin from '@/modules/admin/routes';
import core from '@/modules/core/routes';
import hr from '@/modules/hr/routes';
import inventory from '@/modules/inventory/routes';
import manufacturing from '@/modules/manufacturing/routes';
import purchasing from '@/modules/purchasing/routes';
import sales from '@/modules/sales/routes';
import { addTexts } from '@/shared/i18n';
import type { MenuEntry, ModuleManifest } from '@/shared/modules';
import en from './locales/en.json';
import tr from './locales/tr.json';

/** Every module, in menu order. A module adds its pages in its own routes.tsx, never here. */
export const modules: readonly ModuleManifest[] = [sales, purchasing, manufacturing, inventory, hr, core, admin];

addTexts('app', { en, tr });
for (const module of modules) addTexts(module.id, module.texts);

export interface MenuSection {
  module: ModuleManifest;
  entries: readonly (MenuEntry & { to: string })[];
}

/** The menu for these roles: each module's section, with the entries they may see. */
export function menuFor(roles: readonly string[]): MenuSection[] {
  return modules
    .map((module) => ({
      module,
      entries: module.menu
        .filter((entry) => (entry.roles ?? module.menuRoles).some((role) => roles.includes(role)))
        .map((entry) => ({ ...entry, to: `${module.basePath}/${entry.path}` })),
    }))
    .filter((section) => section.entries.length > 0);
}
