import type { ModuleManifest } from '@/shared/modules';
import { Roles } from '@/shared/roles';
import en from './locales/en.json';
import tr from './locales/tr.json';
import { CustomerPage } from './pages/customers/CustomerPage';
import { CustomersPage } from './pages/customers/CustomersPage';
import { NewCustomerPage } from './pages/customers/NewCustomerPage';
import { DepartmentPage } from './pages/departments/DepartmentPage';
import { DepartmentsPage } from './pages/departments/DepartmentsPage';
import { NewDepartmentPage } from './pages/departments/NewDepartmentPage';
import { ItemPage } from './pages/items/ItemPage';
import { ItemsPage } from './pages/items/ItemsPage';
import { NewItemPage } from './pages/items/NewItemPage';
import { LocationPage } from './pages/locations/LocationPage';
import { LocationsPage } from './pages/locations/LocationsPage';
import { NewLocationPage } from './pages/locations/NewLocationPage';
import { NewSupplierPage } from './pages/suppliers/NewSupplierPage';
import { SupplierPage } from './pages/suppliers/SupplierPage';
import { SuppliersPage } from './pages/suppliers/SuppliersPage';

/**
 * Master data: ceksioglu. User accounts are in modules/admin.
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
  menu: [
    { path: 'items', label: 'items.title' },
    { path: 'customers', label: 'customers.title', roles: [Roles.Sales, Roles.Admin] },
    { path: 'suppliers', label: 'suppliers.title', roles: [Roles.Purchasing, Roles.Admin] },
    { path: 'departments', label: 'departments.title' },
    { path: 'locations', label: 'locations.title' },
  ],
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
    {
      path: 'customers',
      children: [
        { index: true, element: <CustomersPage /> },
        { path: 'new', element: <NewCustomerPage /> },
        { path: ':id', element: <CustomerPage /> },
      ],
    },
    {
      path: 'suppliers',
      children: [
        { index: true, element: <SuppliersPage /> },
        { path: 'new', element: <NewSupplierPage /> },
        { path: ':id', element: <SupplierPage /> },
      ],
    },
    {
      path: 'departments',
      children: [
        { index: true, element: <DepartmentsPage /> },
        { path: 'new', element: <NewDepartmentPage /> },
        { path: ':id', element: <DepartmentPage /> },
      ],
    },
    {
      path: 'locations',
      children: [
        { index: true, element: <LocationsPage /> },
        { path: 'new', element: <NewLocationPage /> },
        { path: ':id', element: <LocationPage /> },
      ],
    },
  ],
  texts: { en, tr },
};

export default core;
