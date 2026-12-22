import type { ModuleManifest } from '@/shared/modules';
import { Roles } from '@/shared/roles';
import en from './locales/en.json';
import tr from './locales/tr.json';
import { CountPage } from './pages/counts/CountPage';
import { BelowReorderPage } from './pages/reorder/BelowReorderPage';
import { BalancesPage } from './pages/stock/BalancesPage';
import { MovementPage } from './pages/stock/MovementPage';
import { MovementsPage } from './pages/stock/MovementsPage';
import { NewTransferPage } from './pages/transfers/NewTransferPage';
import { TransferPage } from './pages/transfers/TransferPage';
import { TransfersPage } from './pages/transfers/TransfersPage';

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
  menu: [
    { path: 'stock', label: 'balances.title' },
    { path: 'movements', label: 'movements.title' },
    { path: 'count', label: 'count.title' },
    { path: 'transfers', label: 'transfers.title' },
    { path: 'below-reorder', label: 'reorder.title' },
  ],
  // Nested, so ".." in a page goes back to the list.
  routes: [
    { path: 'stock', element: <BalancesPage /> },
    {
      path: 'movements',
      children: [
        { index: true, element: <MovementsPage /> },
        { path: ':id', element: <MovementPage /> },
      ],
    },
    { path: 'count', element: <CountPage /> },
    {
      path: 'transfers',
      children: [
        { index: true, element: <TransfersPage /> },
        { path: 'new', element: <NewTransferPage /> },
        { path: ':id', element: <TransferPage /> },
      ],
    },
    { path: 'below-reorder', element: <BelowReorderPage /> },
  ],
  texts: { en, tr },
};

export default inventory;
